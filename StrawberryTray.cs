using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace CodexUsage
{
    // Own the notification icon so Windows can route rich-preview and selection
    // messages here. The card is independent of the main window's visibility.
    internal sealed class StrawberryTray : IDisposable
    {
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        private struct NotifyData
        {
            public uint size;
            public IntPtr window;
            public uint id,flags,message;
            public IntPtr icon;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string tip;
            public uint state,mask;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=256)] public string info;
            public uint version;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)] public string title;
            public uint infoFlags;
            public Guid guid;
            public IntPtr balloon;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct IconKey { public uint size; public IntPtr window; public uint id; public Guid guid; }
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,EntryPoint="Shell_NotifyIconW",ExactSpelling=true)]
        private static extern bool Notify(uint action,ref NotifyData info);
        [DllImport("shell32.dll",ExactSpelling=true)]
        private static extern int Shell_NotifyIconGetRect(ref IconKey key,out Overlay.Box bounds);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int RegisterWindowMessage(string name);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);

        internal const int Callback=0x8000+701;
        internal const int Move=0x200, Down=0x201, Up=0x202, Double=0x203, RightDown=0x204, RightUp=0x205;
        internal const int PopupOpen=0x406, PopupClose=0x407, Select=0x400, KeySelect=0x401, Context=0x7B;
        private const int HoverMs=155, HoldMs=300;
        private const uint IconId=1, Add=0, Modify=1, Delete=2, SetVersion=4;
        private static readonly int TaskbarCreated=RegisterWindowMessage("TaskbarCreated");
        private readonly Stopwatch clock=Stopwatch.StartNew();
        private readonly DispatcherTimer poll=new DispatcherTimer(DispatcherPriority.Normal);
        private readonly DispatcherTimer retry=new DispatcherTimer(DispatcherPriority.Background);
        private readonly Forms.ContextMenuStrip menu;
        private readonly Drawing.Icon icon;
        private readonly Action toggle;
        internal readonly TrayPreview Preview;
        private readonly bool enabled;
        private HwndSource source;
        private IntPtr hwnd;
        private bool disposed,registered,modern;
        private bool over,ignoreUntilLeave,pressed,skipRelease,canceledPress;
        private long arrivedAt,pressedAt,lastRelease=-2000,lastContext=-2000;
        private Drawing.Rectangle rect,hit;
        internal bool Tracking { get { return poll.IsEnabled; } }
        internal bool Registered { get { return registered; } }
        internal bool Modern { get { return modern; } }

        internal StrawberryTray(Dashboard view,Drawing.Icon image,Forms.ContextMenuStrip options,Action select,bool native)
        {
            Preview=new TrayPreview(view);
            enabled=native; icon=image; menu=options; toggle=select;
            poll.Interval=TimeSpan.FromMilliseconds(55);
            poll.Tick+=delegate { Step(Forms.Cursor.Position,clock.ElapsedMilliseconds); };
            retry.Interval=TimeSpan.FromSeconds(2);
            retry.Tick+=delegate { Install(); };
        }
        internal void Attach(IntPtr owner)
        {
            hwnd=owner;
            source=HwndSource.FromHwnd(owner);
            source.AddHook(OnMessage);
            if(enabled) Install();
        }
        private NotifyData Identity()
        {
            return new NotifyData {size=(uint)Marshal.SizeOf(typeof(NotifyData)),window=hwnd,id=IconId};
        }
        private void Install()
        {
            if(disposed || !enabled || hwnd==IntPtr.Zero) return;
            var data=Identity();
            // NIF_MESSAGE | NIF_ICON only. A native text tooltip would cover the custom card.
            data.flags=3; data.message=Callback; data.icon=icon.Handle;
            registered=Notify(Add,ref data) || Notify(Modify,ref data);
            if(!registered){retry.Start(); return;}
            retry.Stop();
            data.version=4;
            modern=Notify(SetVersion,ref data);
        }
        internal bool TryIconRect(out Drawing.Rectangle region)
        {
            region=Drawing.Rectangle.Empty;
            if(!registered || disposed) return false;
            var key=new IconKey{size=(uint)Marshal.SizeOf(typeof(IconKey)),window=hwnd,id=IconId};
            Overlay.Box b;
            if(Shell_NotifyIconGetRect(ref key,out b)!=0 || b.Right<=b.Left || b.Bottom<=b.Top) return false;
            region=Drawing.Rectangle.FromLTRB(b.Left,b.Top,b.Right,b.Bottom);
            return true;
        }
        private IntPtr OnMessage(IntPtr owner,int msg,IntPtr wp,IntPtr lp,ref bool handled)
        {
            if(disposed) return IntPtr.Zero;
            if(msg==TaskbarCreated && msg!=0 && enabled)
            {
                Reset(); registered=false;
                Install();
                return IntPtr.Zero;
            }
            if(msg!=Callback) return IntPtr.Zero;
            int packed=unchecked((int)lp.ToInt64());
            if(modern && ((packed>>16)&65535)!=IconId) return IntPtr.Zero;
            handled=true;
            Receive(packed&65535,Forms.Cursor.Position,clock.ElapsedMilliseconds);
            return IntPtr.Zero;
        }
        private void StartHover(Drawing.Point p,long time)
        {
            if(over && hit.Contains(p)) return;
            double dpi=TrayPreview.MonitorScale(p);
            int pad=(int)Math.Round(6*dpi);
            if(!TryIconRect(out rect) || !Drawing.Rectangle.Inflate(rect,pad,pad).Contains(p))
            {
                int half=(int)Math.Round(12*dpi);
                rect=new Drawing.Rectangle(p.X-half,p.Y-half,half*2,half*2);
            }
            hit=Drawing.Rectangle.Inflate(rect,(int)Math.Round(3*dpi),pad);
            arrivedAt=time; over=true; ignoreUntilLeave=false;
            poll.Start();
        }
        internal void Receive(int code,Drawing.Point p,long time)
        {
            if(disposed || menu.Visible) return;
            switch(code)
            {
                case Move:
                case PopupOpen:
                    StartHover(p,time);
                    if(code==PopupOpen && !pressed) arrivedAt=time-HoverMs;
                    Step(p,time);
                    return;
                case PopupClose:
                    // Explorer can send a close message after its own timeout.
                    // Keep the card open for as long as the pointer is on the kitten.
                    if(!hit.Contains(p)) Reset();
                    return;
                case Double:
                case Down:
                    StartHover(p,time);
                    pressed=true; pressedAt=time; canceledPress=false;
                    ignoreUntilLeave=false;
                    skipRelease=code==Double && time-lastRelease<Forms.SystemInformation.DoubleClickTime;
                    return;
                case Up:
                case Select:
                    // Explorer can send a selection as well as a button release.
                    if(!pressed && time-lastRelease<350) return;
                    if(canceledPress) { canceledPress=false; lastRelease=time; return; }
                    bool held=pressed && (time-pressedAt>=HoldMs || skipRelease);
                    lastRelease=time; pressed=false; skipRelease=false;
                    if (over && !hit.Contains(p)) { Reset(); return; }
                    if(held)
                    {
                        if(over && hit.Contains(p)) Preview.Reveal(rect,true);
                        else Reset();
                        return;
                    }
                    StartHover(p,time);
                    ignoreUntilLeave=true; Preview.Dismiss();
                    toggle();
                    return;
                case KeySelect:
                    Reset(); canceledPress=false; lastRelease=time; toggle(); return;
                case RightDown:
                    Reset(); return;
                case RightUp:
                case Context:
                    if(time-lastContext<180) return;
                    lastContext=time; Reset();
                    Drawing.Rectangle box;
                    if(code==Context && TryIconRect(out box) && !box.Contains(p))
                        p=new Drawing.Point(box.Left+box.Width/2,box.Top);
                    SetForegroundWindow(hwnd);
                    menu.Show(p);
                    return;
            }
        }
        internal void Step(Drawing.Point pointer,long now)
        {
            if(disposed || !over || menu.Visible || !hit.Contains(pointer))
            {
                Reset(); return;
            }
            if(ignoreUntilLeave || Preview.IsVisible) return;
            if(pressed ? now-pressedAt>=HoldMs : now-arrivedAt>=HoverMs)
                Preview.Reveal(rect,true);
        }
        internal void Apply(Summary report)
        {
            if(!disposed) Preview.Card.Apply(report,Preview.IsVisible);
        }
        internal void Reset()
        {
            poll.Stop();
            if(pressed) canceledPress=true;
            over=false; pressed=false; skipRelease=false; ignoreUntilLeave=false;
            Preview.Dismiss();
        }
        public void Dispose()
        {
            if(disposed) return;
            disposed=true;
            retry.Stop();
            Reset();
            if(registered)
            {
                var data=Identity();
                Notify(Delete,ref data);
                registered=false;
            }
            if(source!=null && !source.IsDisposed) source.RemoveHook(OnMessage);
            Preview.Close();
        }
    }
}
