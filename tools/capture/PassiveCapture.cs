// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;
using DeviceCompanion;

internal sealed class PassiveCapture : Form
{
    private readonly Label instruction = new Label();
    private readonly Label progress = new Label();
    private readonly Button start = new Button();
    private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    private readonly Stopwatch clock = new Stopwatch();
    private readonly Stopwatch waiting = Stopwatch.StartNew();
    private readonly object gate = new object();
    private readonly Dictionary<IntPtr,bool> devices = new Dictionary<IntPtr,bool>();
    private readonly StreamWriter log;
    private readonly string outputPath;
    private volatile bool capturing, stop;
    private Task reader;
    private int phase = -1, rawCount, vendorCount, excluded, dropped;
    private bool finishing, finished;
    private readonly int[] ends = { 5,23,33,43,53,63,73,83 };
    private readonly string[] steps = {
        "BASELINE: keep the mouse still; no buttons.",
        "DPI: press the physical DPI button SIX times,\r\nabout 2 seconds apart. Count carefully.",
        "BACK SIDE BUTTON: press and release THREE times.",
        "FORWARD SIDE BUTTON: press and release THREE times.",
        "WHEEL: scroll UP 3 notches, pause, then DOWN 3.",
        "MIDDLE CLICK: press and release the wheel THREE times.",
        "LEFT / RIGHT: click LEFT twice, then RIGHT twice.\r\nKeep the pointer in the blank area of this window.",
        "MOVEMENT: gently move the mouse left/right, then up/down."
    };
    [STAThread]
    private static void Main()
    {
        L.Configure("system");
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        try { using(var window = new PassiveCapture()) Application.Run(window); }
        catch(Exception e) { Console.WriteLine("CAPTURE_ERROR " + e); }
    }
    private PassiveCapture()
    {
        string directory=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","captures"));
        Directory.CreateDirectory(directory);
        outputPath = Path.Combine(directory, "passive-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + ".tsv");
        log = new StreamWriter(new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(false));
        log.WriteLine("# IF-603 passive capture; UTC " + DateTime.UtcNow.ToString("o"));
        log.WriteLine("# No WriteFile, feature reports, keyboard registration, input suppression, or injected events. Raw Input uses background INPUTSINK and receiver VID/PID filtering; focus markers contain no other app identity.");
        log.WriteLine("elapsed_ms\tkind\tphase\tdata"); log.Flush();
        Text="Device Companion - Passive capture"; Width=880; Height=530; StartPosition=FormStartPosition.CenterScreen;
        BackColor=Color.FromArgb(243,246,250); Font=new Font("Segoe UI",12); TopMost=true;
        var title=new Label {Text="IF-603 passive input capture",Dock=DockStyle.Top,Height=65,Padding=new Padding(24,15,0,0),Font=new Font("Segoe UI",22,FontStyle.Bold)};
        instruction.Dock=DockStyle.Top; instruction.Height=155; instruction.Padding=new Padding(24,12,18,0);
        instruction.Font=new Font("Segoe UI",17);
        instruction.Text="Click Start capture when ready, then follow each prompt.\r\nBackground capture is enabled for the IF-603 only.\r\nKeep clicks on blank areas to avoid activating other apps.";
        progress.Dock=DockStyle.Top; progress.Height=85; progress.Padding=new Padding(24,10,12,0);
        progress.Text="83 seconds. Six DPI presses normally return to the starting stage.\r\nPhysical button presses still affect the mouse; no software settings will be written.";
        start.Text="Start capture"; start.Size=new Size(180,44); start.Location=new Point(24,335);
        start.Click += async delegate { await StartCapture(); };
        Controls.Add(start); Controls.Add(progress); Controls.Add(instruction); Controls.Add(title);
        timer.Interval=100; timer.Tick += async delegate { await TickCapture(); }; timer.Start();
        Shown += delegate { Console.WriteLine("CAPTURE_READY " + outputPath); Console.Out.Flush(); };
        Activated += delegate { if(capturing) Record("focus","capture_window_active"); };
        Deactivate += delegate { if(capturing) Record("focus","capture_window_inactive"); };
        FormClosing += async delegate(object sender,FormClosingEventArgs e) {
            if(!finished && (capturing || reader!=null)) {e.Cancel=true;await Finish("cancelled");}
        };
    }
    private void Record(string kind,string data)
    {
        lock(gate) { log.WriteLine(clock.Elapsed.TotalMilliseconds.ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+"\t"+kind+"\t"+phase+"\t"+data.Replace('\t',' ')); }
    }
    private async Task StartCapture()
    {
        start.Enabled=false; instruction.Text="Acquiring read-only receiver access...";
        try
        {
            var device=PeripheralRegistry.Default.Discover();
            if(device.Identity.Transport!=PointerTransport.WirelessReceiver)throw new InvalidOperationException("This capture is receiver-only; disconnect the mouse cable.");
            string path=device.Endpoint.NativePath;
            SafeFileHandle handle=await Task.Run(delegate {
                for(int i=0;i<30;i++) {
                    var candidate=CreateFile(path,0x80000000,0,IntPtr.Zero,3,0x40000000,IntPtr.Zero);
                    if(!candidate.IsInvalid)return candidate;
                    int error=Marshal.GetLastWin32Error();candidate.Dispose();
                    if(error!=32)throw new System.ComponentModel.Win32Exception(error);
                    Thread.Sleep(80);
                }
                throw new IOException("Receiver busy. Pause companion live updates and try again.");
            });
            var registration=new RawDevice {Page=1,Usage=2,Flags=0x100,Window=Handle};
            if(!RegisterRawInputDevices(new[]{registration},1,(uint)Marshal.SizeOf(typeof(RawDevice)))) {handle.Dispose();throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());}
            Record("receiver",path); clock.Start(); capturing=true;
            Record("focus",ContainsFocus ? "capture_window_active" : "capture_window_inactive");
            reader=Task.Run(delegate { ReadVendor(handle); });
            start.Visible=false;
            Console.WriteLine("CAPTURE_STARTED duration=83s"); Console.Out.Flush();
        }
        catch(Exception e) {instruction.Text="Not recording: "+e.GetBaseException().Message;start.Enabled=true;Record("start_error",e.GetBaseException().Message);}
    }
    private async Task TickCapture()
    {
        if(finished || finishing)return;
        if(!capturing) {if(waiting.Elapsed.TotalMinutes>5) {Record("cancelled","start deadline reached");finished=true;log.Dispose();Close();}return;}
        double seconds=clock.Elapsed.TotalSeconds;
        int next=0;while(next<ends.Length && seconds>=ends[next])next++;
        if(next>=ends.Length) {await Finish("complete");return;}
        if(next!=phase) {phase=next;instruction.Text=steps[phase];Record("phase",steps[phase].Replace("\r\n"," "));}
        progress.Text="Step "+(phase+1)+" / 8   |   "+Math.Ceiling(ends[phase]-seconds)+" seconds left in this step\r\nMouse reports: "+rawCount+"   |   Vendor reports: "+vendorCount+"\r\nBackground capture active. Do not close this window until finished.";
    }
    private async Task Finish(string reason)
    {
        if(finishing || finished)return;
        finishing=true;capturing=false;stop=true;
        instruction.Text="Stopping capture and releasing receiver...";
        if(reader!=null)await reader;
        Record("end",reason+" raw="+rawCount+" vendor="+vendorCount+" excluded="+excluded+" dropped="+dropped);
        lock(gate) {log.Flush();log.Dispose();}
        finished=true;timer.Stop();TopMost=false;
        instruction.Text="Capture finished. You can return to the chat.\r\nReceiver released; companion reads can resume.";
        progress.Text=outputPath+"\r\nMouse reports: "+rawCount+"   Vendor reports: "+vendorCount;
        Console.WriteLine("CAPTURE_DONE "+outputPath+" raw="+rawCount+" vendor="+vendorCount+" reason="+reason);Console.Out.Flush();
        // Leave the visible result briefly, then terminate so the caller receives the artifact.
        await Task.Delay(4000);Close();
    }
    private void ReadVendor(SafeFileHandle handle)
    {
        IntPtr buffer=Marshal.AllocHGlobal(65),ov=Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Overlapped)));
        using(handle) using(var ev=CreateEvent(IntPtr.Zero,true,false,null))
        {
            try {
                if(ev.IsInvalid)throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                byte[] bytes=new byte[65];
                while(!stop) {
                    ResetEvent(ev);Marshal.StructureToPtr(new Overlapped{Event=ev.DangerousGetHandle()},ov,false);
                    uint count;bool ok=ReadFile(handle,buffer,65,out count,ov);
                    if(!ok) {
                        int error=Marshal.GetLastWin32Error();if(error!=997)throw new System.ComponentModel.Win32Exception(error);
                        uint wait=WaitForSingleObject(ev,200);
                        if(wait!=0) {CancelIoEx(handle,ov);GetOverlappedResult(handle,ov,out count,true);if(wait==258)continue;throw new IOException("Wait failed");}
                        if(!GetOverlappedResult(handle,ov,out count,false))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                    }
                    if(count>65)throw new IOException("Oversized vendor report");
                    Marshal.Copy(buffer,bytes,0,(int)count);
                    if(vendorCount<2000) {vendorCount++;Record("vendor",BitConverter.ToString(bytes,0,(int)count).Replace('-',' '));}
                    else dropped++;
                }
            }catch(Exception e){Record("vendor_error",e.Message);}
            finally{Marshal.FreeHGlobal(buffer);Marshal.FreeHGlobal(ov);}
        }
    }
    protected override void WndProc(ref Message message)
    {
        if(message.Msg==0xff && capturing)
        {
            uint size=0;uint header=(uint)(IntPtr.Size==8?24:16);
            if(GetRawInputData(message.LParam,0x10000003,IntPtr.Zero,ref size,header)==0 && size>=header+24 && size<4096)
            {
                IntPtr memory=Marshal.AllocHGlobal((int)size);
                try {
                    if(GetRawInputData(message.LParam,0x10000003,memory,ref size,header)==size && Marshal.ReadInt32(memory)==0)
                    {
                        IntPtr device=Marshal.ReadIntPtr(memory,8);bool match;
                        if(!devices.TryGetValue(device,out match)) {
                            uint chars=0;GetRawInputDeviceInfo(device,0x20000007,null,ref chars);
                            var text=new StringBuilder((int)chars+1);
                            if(GetRawInputDeviceInfo(device,0x20000007,text,ref chars)==uint.MaxValue)match=false;
                            else match=text.ToString().IndexOf("vid_a8a5&pid_2255",StringComparison.OrdinalIgnoreCase)>=0;
                            devices[device]=match;
                            if(match)Record("raw_device",text.ToString());
                        }
                        if(match) {
                            if(rawCount<30000) {
                                int offset=(int)header;rawCount++;
                                Record("mouse","flags="+(ushort)Marshal.ReadInt16(memory,offset)+" buttons="+((ushort)Marshal.ReadInt16(memory,offset+4)).ToString("X4")+
                                    " wheel="+Marshal.ReadInt16(memory,offset+6)+" rawButtons="+Marshal.ReadInt32(memory,offset+8)+" dx="+Marshal.ReadInt32(memory,offset+12)+" dy="+Marshal.ReadInt32(memory,offset+16));
                            } else dropped++;
                        }else excluded++;
                    }
                }finally{Marshal.FreeHGlobal(memory);}
            }
        }
        base.WndProc(ref message);
    }
    protected override void Dispose(bool disposing) {if(disposing){timer.Dispose();if(!finished)log.Dispose();}base.Dispose(disposing);}
    [StructLayout(LayoutKind.Sequential)] private struct RawDevice {public ushort Page,Usage;public uint Flags;public IntPtr Window;}
    [StructLayout(LayoutKind.Sequential)] private struct Overlapped {public UIntPtr Internal,InternalHigh;public uint Offset,OffsetHigh;public IntPtr Event;}
    [DllImport("user32.dll",SetLastError=true)] private static extern bool RegisterRawInputDevices(RawDevice[] data,uint count,uint size);
    [DllImport("user32.dll",SetLastError=true)] private static extern uint GetRawInputData(IntPtr raw,uint command,IntPtr data,ref uint size,uint header);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern uint GetRawInputDeviceInfo(IntPtr device,uint command,StringBuilder data,ref uint size);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern SafeFileHandle CreateFile(string path,uint access,uint share,IntPtr security,uint creation,uint flags,IntPtr template);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern SafeFileHandle CreateEvent(IntPtr security,bool manual,bool initial,string name);
    [DllImport("kernel32.dll")] private static extern bool ResetEvent(SafeFileHandle handle);
    [DllImport("kernel32.dll",SetLastError=true)] private static extern bool ReadFile(SafeFileHandle handle,IntPtr buffer,uint length,out uint transferred,IntPtr ov);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(SafeFileHandle handle,uint timeout);
    [DllImport("kernel32.dll")] private static extern bool CancelIoEx(SafeFileHandle handle,IntPtr ov);
    [DllImport("kernel32.dll",SetLastError=true)] private static extern bool GetOverlappedResult(SafeFileHandle handle,IntPtr ov,out uint transferred,bool wait);
}
