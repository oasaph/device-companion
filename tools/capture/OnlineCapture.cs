// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using DeviceCompanion;
internal sealed class OnlineCapture:Form
{
    readonly Label prompt=new Label(),status=new Label();
    readonly Button start=new Button();
    readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer();
    readonly Stopwatch elapsed=new Stopwatch(),waiting=Stopwatch.StartNew();
    readonly object gate=new object();readonly StreamWriter log;readonly string path;
    volatile bool stop,recording;volatile int phase=-1;
    bool finishing,finished;Task worker;
    int replies,timeouts;string latest="Waiting for Start";
    readonly int[] ends={20,50,80};
    readonly string[] instructions={
        "LEAVE MOUSE ON. Move it gently occasionally.\r\nKeep the receiver plugged in; take the mouse off its charging dock.",
        "TURN THE MOUSE OFF NOW using its physical power switch.\r\nDo NOT unplug the USB receiver. Leave it off until the next prompt.",
        "TURN THE MOUSE ON NOW, in its original receiver / 2.4 GHz mode.\r\nMove it gently. Keep the receiver plugged in until the test ends."
    };
    [STAThread]static void Main(){If603CaptureSession.ConfigureCulture("system");Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);try{using(var f=new OnlineCapture())Application.Run(f);}catch(Exception e){Console.WriteLine("ONLINE_ERROR "+e);}}
    OnlineCapture()
    {
        string directory=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","captures"));
        Directory.CreateDirectory(directory);path=Path.Combine(directory,"online-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+".tsv");
        log=new StreamWriter(new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read));
        log.WriteLine("# "+DateTime.UtcNow.ToString("o")+"; source-backed ED online query + verified30 battery query only; no configuration writes");
        log.WriteLine("# Physical state inferred from timed prompts, not independently sensed. Timeout closes handle and waits3s before reopening; no sequence IDs on wire.");
        log.WriteLine("elapsed_ms\tkind\tphase\tdata");log.Flush();
        Text="Device Companion - Online status test";Size=new Size(940,480);StartPosition=FormStartPosition.CenterScreen;TopMost=true;Font=new Font("Segoe UI",12);BackColor=Color.FromArgb(243,246,250);
        var title=new Label{Text="Mouse online-status discovery",Dock=DockStyle.Top,Height=65,Padding=new Padding(20,15,0,0),Font=new Font("Segoe UI",23,FontStyle.Bold)};
        prompt.Dock=DockStyle.Top;prompt.Height=160;prompt.Padding=new Padding(20,12,10,0);prompt.Font=new Font("Segoe UI",17);prompt.Text="Leave the mouse ON, off its dock, with the receiver connected.\r\nClick Start when ready. The test runs automatically for 80 seconds.\r\nUse only the mouse's power switch when prompted.";
        status.Dock=DockStyle.Top;status.Height=85;status.Padding=new Padding(20,10,0,0);status.Text="20s ON → 30s OFF → 30s ON. No keyboard/mouse activity recording.";
        start.Text="Start online test";start.Size=new Size(205,40);start.Location=new Point(20,325);start.Click+=async delegate{await Begin();};
        Controls.Add(start);Controls.Add(status);Controls.Add(prompt);Controls.Add(title);
        timer.Interval=100;timer.Tick+=async delegate{await Tick();};timer.Start();
        Shown+=delegate{Console.WriteLine("ONLINE_READY "+path);Console.Out.Flush();};
        FormClosing+=async delegate(object s,FormClosingEventArgs e){if(!finished){e.Cancel=true;await Finish("cancelled");}};
    }
    void Record(string kind,string data){lock(gate){log.WriteLine(elapsed.Elapsed.TotalMilliseconds.ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+"\t"+kind+"\t"+phase+"\t"+data);log.Flush();}}
    async Task Begin()
    {
        start.Enabled=false;prompt.Text="Opening receiver...";
        try{
            var device=await Task.Run(delegate{for(int attempt=0;;attempt++){try{return new If603CaptureSession();}catch(System.ComponentModel.Win32Exception e){if((e.NativeErrorCode!=32&&e.NativeErrorCode!=33)||attempt>=24)throw;Thread.Sleep(200);}}});
            if(device.Transport!=PointerTransport.WirelessReceiver){device.Dispose();throw new InvalidOperationException("This online-status capture is receiver-only. Unplug the mouse cable and connect its receiver.");}
            elapsed.Start();recording=true;start.Visible=false;worker=Task.Run(delegate{CaptureReports(device);});Console.WriteLine("ONLINE_STARTED duration=80s");Console.Out.Flush();
        }catch(Exception e){Record("start_error",e.GetBaseException().Message);prompt.Text="Not recording: "+e.GetBaseException().Message;start.Enabled=true;Console.WriteLine("ONLINE_ERROR "+e.GetBaseException().Message);}
    }
    async Task Tick()
    {
        if(finished||finishing)return;
        if(!recording){if(waiting.Elapsed.TotalMinutes>5)await Finish("not_started");return;}
        int next=0;while(next<ends.Length&&elapsed.Elapsed.TotalSeconds>=ends[next])next++;
        if(next==ends.Length){await Finish("complete");return;}
        if(phase!=next){phase=next;prompt.Text=instructions[next];Record("phase",instructions[next].Replace("\r\n"," "));Console.WriteLine("ONLINE_STEP "+next+" "+(next==1?"TURN MOUSE OFF":next==2?"TURN MOUSE ON":"KEEP MOUSE ON"));Console.Out.Flush();}
        status.Text="Step "+(phase+1)+" / 3  |  "+Math.Ceiling(ends[phase]-elapsed.Elapsed.TotalSeconds)+" seconds remaining\r\n"+latest+"\r\nReplies: "+replies+"   Timeouts: "+timeouts+" (timeouts are observations, not proof of offline state)";
    }
    void CaptureReports(If603CaptureSession initial)
    {
        If603CaptureSession device=initial;
        byte[] raw=new byte[64];
        long nextQuery=0,pendingAt=-1;int pendingCommand=0,sequence=0;int previousPhase=-2;
        try{
            while(!stop)
            {
                int currentPhase=phase;if(currentPhase<0){Thread.Sleep(20);continue;}
                long now=elapsed.ElapsedMilliseconds;
                if(device==null){if(now<nextQuery){Thread.Sleep(50);continue;}try{device=new If603CaptureSession();if(device.Transport!=PointerTransport.WirelessReceiver){device.Dispose();device=null;throw new InvalidOperationException("Receiver-only capture: disconnect the mouse cable.");}Record("receiver_open","metadata/open succeeded");}catch(Exception e){Record("open_error",e.GetBaseException().Message);nextQuery=now+3000;Thread.Sleep(50);continue;}}
                if(currentPhase!=previousPhase){previousPhase=currentPhase;nextQuery=Math.Max(nextQuery,now+1000);}
                try{
                    if(pendingAt<0&&now>=nextQuery){
                        // Three online reads followed by one battery reference; ED request is static vendor evidence.
                        pendingCommand=sequence++%4==3?0x30:0xed;
                        byte[] prefix=pendingCommand==0xed?new byte[]{0x55,0xed,0,1,0x2e,0,0,0}:new byte[]{0x55,0x30,0xa5,0x0b,0x2e,1,1,0,0,0};
                        Record("query_tx","00 "+BitConverter.ToString(prefix).Replace('-',' '));
                        device.SendQuery(pendingCommand==0xed?If603ReadQuery.Online:If603ReadQuery.Battery,2000);pendingAt=elapsed.ElapsedMilliseconds;nextQuery=pendingAt+3000;
                    }
                    if(device.TryReadReport(raw,150)){
                        Record("report_rx","00 "+BitConverter.ToString(raw).Replace('-',' '));
                        if(pendingAt>=0&&raw[0]==0xaa&&raw[1]==pendingCommand&&(pendingCommand!=0xed||raw[2]!=0xae)){
                            replies++;latest=pendingCommand==0xed?"ED reply: payload byte8="+raw[8]+" (vendor labels2 as online)":"Battery reference: "+raw[8]+"%, charge code "+raw[9];
                            Record("query_match","command="+pendingCommand.ToString("X2")+" byte8="+raw[8]+" byte9="+raw[9]+" latency_ms="+(elapsed.ElapsedMilliseconds-pendingAt));pendingAt=-1;
                        }
                    }
                    if(pendingAt>=0&&elapsed.ElapsedMilliseconds-pendingAt>2000){timeouts++;Record("query_timeout","command="+pendingCommand.ToString("X2"));latest="Query timed out; releasing receiver and waiting before reconnect.";device.Dispose();device=null;pendingAt=-1;nextQuery=elapsed.ElapsedMilliseconds+3000;}
                }catch(Exception e){Record("io_error",e.GetBaseException().Message);latest="Read/open issue; retry after3s";device.Dispose();device=null;pendingAt=-1;nextQuery=elapsed.ElapsedMilliseconds+3000;}
            }
        }finally{if(device!=null)device.Dispose();}
    }
    async Task Finish(string reason){if(finishing||finished)return;finishing=true;recording=false;stop=true;if(worker!=null)await worker;Record("end",reason+" replies="+replies+" timeouts="+timeouts);log.Dispose();finished=true;timer.Stop();TopMost=false;prompt.Text="Test finished. Leave the mouse ON in receiver mode.\r\nReturn to chat; companion live updates will be restored.";status.Text=path;Console.WriteLine("ONLINE_DONE "+path+" replies="+replies+" timeouts="+timeouts);Console.Out.Flush();await Task.Delay(3000);Close();}
    protected override void Dispose(bool disposing){if(disposing){timer.Dispose();if(!finished)log.Dispose();}base.Dispose(disposing);}
}
