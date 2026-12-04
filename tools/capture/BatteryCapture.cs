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

internal sealed class BatteryCapture : Form
{
    private readonly Label prompt = new Label();
    private readonly Label status = new Label();
    private readonly Button start = new Button();
    private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    private readonly Stopwatch clock = new Stopwatch();
    private readonly Stopwatch waiting = Stopwatch.StartNew();
    private readonly object gate = new object();
    private readonly StreamWriter log;
    private readonly string path;
    private Task worker;
    private volatile bool stop, recording;
    private volatile int phase = -1;
    private bool finishing, finished;
    private int events, replies, failures;
    private string latest = "No battery reading yet";
    private readonly int[] ends = {30,90,135,180,210};
    private readonly string[] instructions = {
        "OFF CHARGE: take the mouse off its dock / unplug its charging cable.\r\nKeep the USB receiver connected. Gently move the mouse occasionally.",
        "START CHARGING: place the mouse on its powered charging dock.\r\nKeep the USB receiver connected. Leave it charging for this step.",
        "STOP CHARGING: lift the mouse off the dock / unplug the charging cable.\r\nGently move it occasionally; do not change DPI.",
        "START CHARGING AGAIN: place it back on the powered dock.\r\nLeave it charging until the next prompt.",
        "STOP CHARGING AGAIN: remove it from the dock.\r\nGently move it occasionally and wait for capture to finish."
    };
    [STAThread] private static void Main()
    {
        If603CaptureSession.ConfigureCulture("system");
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        try {using(var form=new BatteryCapture())Application.Run(form);}
        catch(Exception e){Console.WriteLine("BATTERY_ERROR "+e);}
    }
    private BatteryCapture()
    {
        string directory=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","captures"));
        Directory.CreateDirectory(directory);
        path=Path.Combine(directory,"battery-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+".tsv");
        log=new StreamWriter(new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read));
        log.WriteLine("# UTC "+DateTime.UtcNow.ToString("o")+"; only query55 30 A5 0B 2E 01 01 00 00 00; no configuration writes");
        log.WriteLine("# First10s of each timed phase are passive; subsequent query every5s. Notifications do not trigger queries. Physical action timing is approximate: prompts only.");
        log.WriteLine("elapsed_ms\tkind\tphase\tdata");log.Flush();
        Text="Device Companion - Battery event confirmation";Size=new Size(940,520);StartPosition=FormStartPosition.CenterScreen;TopMost=true;
        Font=new Font("Segoe UI",12);BackColor=Color.FromArgb(243,246,250);
        var title=new Label{Text="Battery notification confirmation",Dock=DockStyle.Top,Height=65,Padding=new Padding(20,15,0,0),Font=new Font("Segoe UI",23,FontStyle.Bold)};
        prompt.Dock=DockStyle.Top;prompt.Height=175;prompt.Padding=new Padding(20,12,20,0);prompt.Font=new Font("Segoe UI",17);
        prompt.Text="Have the powered charging dock ready. Keep the USB receiver plugged in.\r\nClick Start when ready, then follow the charging prompts.\r\n3½ minutes; no keyboard or mouse-input recording.";
        status.Dock=DockStyle.Top;status.Height=105;status.Padding=new Padding(20,10,0,0);
        status.Text="Prefer the dock: a charging cable connected to a PC may change the USB transport.\r\nIf dock unavailable, use a power-only charger while retaining receiver mode.";
        start.Text="Start battery capture";start.Size=new Size(230,42);start.Location=new Point(20,350);
        start.Click+=async delegate{await Begin();};Controls.Add(start);Controls.Add(status);Controls.Add(prompt);Controls.Add(title);
        timer.Interval=100;timer.Tick+=async delegate{await Tick();};timer.Start();
        Shown+=delegate{Console.WriteLine("BATTERY_READY "+path);Console.Out.Flush();};
        FormClosing+=async delegate(object sender,FormClosingEventArgs e){if(!finished){e.Cancel=true;await Finish("cancelled");}};
    }
    private void Record(string kind,string data){lock(gate){log.WriteLine(clock.Elapsed.TotalMilliseconds.ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+"\t"+kind+"\t"+phase+"\t"+data);log.Flush();}}
    private async Task Begin()
    {
        start.Enabled=false;prompt.Text="Opening receiver...";
        try
        {
            var device=await Task.Run(delegate {
                for(int attempt=0;;attempt++)
                {
                    try{return new If603CaptureSession();}
                    catch(System.ComponentModel.Win32Exception error)
                    {
                        if((error.NativeErrorCode!=32 && error.NativeErrorCode!=33) || attempt>=24)throw;
                        Thread.Sleep(200);
                    }
                }
            });
            clock.Start();recording=true;start.Visible=false;
            worker=Task.Run(delegate{CaptureReports(device);});
            Console.WriteLine("BATTERY_STARTED duration=210s");Console.Out.Flush();
        }
        catch(Exception e)
        {
            var error=e.GetBaseException();
            var native=error as System.ComponentModel.Win32Exception;
            string detail=error.Message+(native==null?"":" (Windows error "+native.NativeErrorCode+")");
            Record("start_error",detail);Console.WriteLine("BATTERY_ERROR "+detail);Console.Out.Flush();
            prompt.Text="Not recording: "+detail+"\r\nPause Live updates in Device Companion, then try again.";
            start.Enabled=true;
        }
    }
    private async Task Tick()
    {
        if(finishing||finished)return;
        if(!recording){if(waiting.Elapsed.TotalMinutes>5)await Finish("not_started");return;}
        if(stop){await Finish("capture_error");return;}
        int next=0;while(next<ends.Length&&clock.Elapsed.TotalSeconds>=ends[next])next++;
        if(next==ends.Length){await Finish("complete");return;}
        if(phase!=next){phase=next;prompt.Text=instructions[next];Record("phase",instructions[next].Replace("\r\n"," "));Console.WriteLine("BATTERY_STEP "+(next+1)+" "+(next==1||next==3?"START CHARGING":"OFF CHARGE"));Console.Out.Flush();}
        status.Text="Step "+(phase+1)+" / 5   |   "+Math.Ceiling(ends[phase]-clock.Elapsed.TotalSeconds)+" seconds remaining\r\n"+latest+"\r\nD0 events: "+events+"   Query replies: "+replies+"   Errors: "+failures;
    }
    private void CaptureReports(If603CaptureSession device)
    {
        using(device)
        {
            try
            {
                if(device.Transport!=PointerTransport.WirelessReceiver)throw new InvalidOperationException("This dock-cycle capture is receiver-only. Disconnect the mouse cable and connect its receiver.");
                byte[] raw=new byte[64];
                byte[] prefix={0x55,0x30,0xa5,0x0b,0x2e,1,1,0,0,0};
                long lastQuery=-10000;long pendingAt=-1;int previousPhase=-2;
                while(!stop)
                {
                    int currentPhase=phase;long now=clock.ElapsedMilliseconds;
                    if(currentPhase<0){Thread.Sleep(20);continue;}
                    long phaseStart=currentPhase==0?0:ends[currentPhase-1]*1000L;
                    if(currentPhase!=previousPhase){previousPhase=currentPhase;lastQuery=phaseStart+5000;}
                    if(pendingAt<0 && now-phaseStart>=10000 && now-lastQuery>=5000)
                    {
                        Record("query_tx","00 "+BitConverter.ToString(prefix).Replace('-',' '));
                        device.SendQuery(If603ReadQuery.Battery,2000);
                        lastQuery=clock.ElapsedMilliseconds;pendingAt=lastQuery;
                    }
                    if(device.TryReadReport(raw,150))
                    {
                        Record("report_rx","00 "+BitConverter.ToString(raw).Replace('-',' '));
                        if(raw[0]==0xaa&&raw[1]==0xfa&&(raw[2]==0xae||raw[2]==0xa5)&&raw[8]==0xd0)
                        {events++;latest="D0 candidate: byte9="+raw[9]+", byte10="+raw[10]+" (not assumed battery yet)";}
                        if(raw[0]==0xaa&&raw[1]==0x30)
                        {
                            bool valid=raw[2]==0xa5&&raw[3]==0x0b&&raw[4]==0x0a&&raw[5]==1&&raw[6]==1&&raw[7]==0&&raw[8]<=100&&raw[9]<=1;
                            if(valid&&pendingAt>=0){replies++;latest="Verified battery query: "+raw[8]+"%   charging code "+raw[9];Record("query_match","percent="+raw[8]+" charging="+raw[9]+" latency_ms="+(clock.ElapsedMilliseconds-pendingAt));pendingAt=-1;}
                            else Record("unmatched_or_invalid_30","pending="+(pendingAt>=0)+" valid="+valid);
                        }
                    }
                    if(pendingAt>=0&&clock.ElapsedMilliseconds-pendingAt>2000)throw new TimeoutException("Battery query timed out; stopping to avoid late-reply ambiguity.");
                }
            }
            catch(Exception e){failures++;latest="Capture error: "+e.GetBaseException().Message;Record("capture_error",e.GetBaseException().Message);Console.WriteLine("BATTERY_ERROR "+e.GetBaseException().Message);Console.Out.Flush();stop=true;}
        }
    }
    private async Task Finish(string reason)
    {
        if(finishing||finished)return;finishing=true;recording=false;stop=true;
        if(worker!=null)await worker;
        Record("end",reason+" d0="+events+" battery_replies="+replies+" errors="+failures);
        log.Dispose();finished=true;timer.Stop();TopMost=false;
        prompt.Text="Capture finished. Return to the chat.\r\nReceiver released; no software settings were changed.";status.Text=path;
        Console.WriteLine("BATTERY_DONE "+path+" d0="+events+" replies="+replies+" errors="+failures);Console.Out.Flush();await Task.Delay(3000);Close();
    }
    protected override void Dispose(bool disposing){if(disposing){timer.Dispose();if(!finished)log.Dispose();}base.Dispose(disposing);}
}
