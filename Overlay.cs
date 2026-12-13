using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

[assembly: AssemblyTitle("Codex Usage")]
[assembly: AssemblyDescription("Local Codex and Hermes Agent usage overlay")]
[assembly: AssemblyProduct("Codex Usage")]
[assembly: AssemblyVersion("1.3.0.0")]

namespace CodexUsage
{
    internal static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            AppContext.SetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges",false);
            AppContext.SetSwitch("Switch.System.Windows.DoNotUsePresentationDpiCapabilityTier2OrGreater",false);
            Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            Thread.CurrentThread.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            bool first;
            using (var reveal = new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\CodexUsage.Astra.Show.12419"))
            using (var single = new Mutex(true,@"Local\CodexUsage.Astra.Instance.12419",out first))
            {
                if (!first) { reveal.Set(); return; }
                try
                {
                    var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                    var window = new Overlay();
                    app.MainWindow = window;
                    if(Array.IndexOf(args,"--tray")>=0)
                    {
                        window.Opacity=0;
                        window.Loaded+=delegate {
                            if(window.Opacity==0) { window.Hide(); window.Opacity=1; }
                        };
                    }
                    RegisteredWaitHandle listen = ThreadPool.RegisterWaitForSingleObject(reveal,delegate {
                        if (!app.Dispatcher.HasShutdownStarted)
                            app.Dispatcher.BeginInvoke(new Action(window.ShowPanel));
                    },null,Timeout.Infinite,false);
                    try { app.Run(window); }
                    finally { listen.Unregister(null); }
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Codex Usage could not start.\n" + ex.GetBaseException().Message,
                                    "Codex Usage", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                finally { single.ReleaseMutex(); }
            }
        }
    }

    internal sealed class Overlay : Window
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct Box { public int Left,Top,Right,Bottom; }
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window,out Box info);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int w,int h,uint flags);
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window,int n);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr window,int n,int flags);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);
        private static readonly IntPtr Above = new IntPtr(-1);
        private readonly Dashboard view = new Dashboard();
        private readonly StrawberryTray tray;
        private readonly Forms.ContextMenuStrip menu;
        private readonly Forms.ToolStripMenuItem visibilityItem;
        private readonly Drawing.Icon icon;
        private readonly LiveMeter meter;
        private IntPtr handle;
        private bool quitting, placed, armed, resizing;
        private int edgeX, edgeY;
        private double zoom = 1.0;
        private Box beforeResize;
        private Point startPointer;
        private double startZoom;
        private Point downPoint;
        private readonly string location = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                                        "CodexUsage","position.txt");

        internal Overlay() : this(null,null) { }
        internal Overlay(string localSessionPath, string settingsFile, string hermesHome=null)
        {
            if (settingsFile != null) location = settingsFile;
            Title = "Codex Usage";
            Width = view.Panel.Width; Height = view.Panel.Height;
            WindowStartupLocation = WindowStartupLocation.Manual;
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
            ShowActivated = false; ShowInTaskbar = false; Topmost = true;
            AllowsTransparency = true; Background = Brushes.Transparent;
            ReadZoom();
            Content = new System.Windows.Controls.Viewbox { Child = view.Panel, Stretch = Stretch.Uniform };
            SourceInitialized += InitHandle;
            Loaded += delegate {
                if (placed) return;
                Restore(); placed = true;
                Microsoft.Win32.SystemEvents.DisplaySettingsChanged += DisplaysChanged;
                meter.Start();
            };
            MouseLeftButtonDown += OnPress;
            MouseLeftButtonUp += delegate { armed = false; EndResize(); };
            LostMouseCapture += delegate { if (resizing && !IsMouseCaptured) EndResize(); };
            MouseLeave += delegate { if (!resizing) Cursor = null; };
            MouseMove += OnMove;
            MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                armed = false; e.Handled = true;
                SetForegroundWindow(handle);
                menu.Show(Forms.Cursor.Position);
            };
            KeyDown += delegate(object s,KeyEventArgs e) { if (e.Key == Key.Escape) HidePanel(); };

            menu = new Forms.ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = false };
            menu.Font = new Drawing.Font("Segoe UI Semibold",9.5f);
            visibilityItem = new Forms.ToolStripMenuItem("Hide to tray",null,delegate { Ui(Toggle); });
            menu.Items.Add(visibilityItem);
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add(new Forms.ToolStripMenuItem("Exit",null,delegate { Ui(ExitApp); }));
            if (!SystemParameters.HighContrast)
            {
                menu.BackColor = Drawing.Color.FromArgb(255,247,249);
                menu.ForeColor = Drawing.Color.FromArgb(91,48,72);
                menu.Renderer = new Forms.ToolStripProfessionalRenderer(new StrawberryMenu()) { RoundedEdges=false };
                foreach (Forms.ToolStripItem item in menu.Items)
                    if (item is Forms.ToolStripMenuItem) item.Padding = new Forms.Padding(9,4,9,4);
            }
            menu.Opening += delegate {
                tray.Reset();
                visibilityItem.Text = IsVisible ? "Hide to tray" : "Show overlay";
            };

            using (Stream file = Assembly.GetExecutingAssembly().GetManifestResourceStream("usage.ico"))
            using (var source = new Drawing.Icon(file,Forms.SystemInformation.SmallIconSize))
                icon = (Drawing.Icon)source.Clone();
            tray = new StrawberryTray(view,icon,menu,delegate { Ui(Toggle); },localSessionPath == null);
            Action<Summary> publish = delegate(Summary update) {
                Ui(delegate {
                    if (quitting) return;
                    view.Apply(update);
                    tray.Apply(update);
                });
            };
            meter = localSessionPath == null ? new LiveMeter(publish) : new LiveMeter(localSessionPath,false,publish,hermesHome);
        }

        private void Ui(Action action)
        {
            if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(DispatcherPriority.Normal,action);
        }
        private void InitHandle(object sender, EventArgs e)
        {
            handle = new WindowInteropHelper(this).Handle;
            SetWindowLong(handle,-20,GetWindowLong(handle,-20) | 0x80); // tool window
            tray.Attach(handle);
            Restore();
        }
        private void DisplaysChanged(object sender, EventArgs e)
        {
            Ui(delegate { if(!quitting) { tray.Reset(); if (IsVisible) ClampToScreen(); } });
        }
        private void OnPress(object sender,MouseButtonEventArgs e)
        {
            if (Corner(e.GetPosition(this)))
            {
                armed = false; startZoom = zoom;
                startPointer = PointToScreen(e.GetPosition(this));
                GetWindowRect(handle, out beforeResize);
                resizing = CaptureMouse();
                e.Handled = true;
                return;
            }
            if (e.ClickCount > 1) { armed = false; HidePanel(); e.Handled = true; return; }
            armed = true; downPoint = e.GetPosition(this);
        }
        private bool Corner(Point p)
        {
            double size = Math.Min(38, 17 * Math.Max(1, zoom));
            double rim = ActualHeight * (44.0 / view.Panel.Height);
            edgeX = p.X <= size ? -1 : p.X >= ActualWidth-size ? 1 : 0;
            edgeY = p.Y <= rim+size ? -1 : p.Y >= ActualHeight-size ? 1 : 0;
            bool corner = edgeX != 0 && edgeY != 0;
            Cursor = corner ? (edgeX == edgeY ? Cursors.SizeNWSE : Cursors.SizeNESW) : null;
            return corner;
        }
        private void ZoomTo(double value)
        {
            zoom = Math.Max(0.9,Math.Min(4,value));
            Width = Math.Round(view.Panel.Width * zoom);
            Height = Math.Round(view.Panel.Height * zoom);
        }
        private void ReadZoom()
        {
            try
            {
                if (!File.Exists(location)) return;
                string[] xy = File.ReadAllText(location).Split(',');
                double factor;
                if (xy.Length >= 3 && double.TryParse(xy[2],NumberStyles.Float,CultureInfo.InvariantCulture,out factor)
                    && factor >= 0.9 && factor <= 4) ZoomTo(factor);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        private void SizeFromCorner(Point current)
        {
            double w = beforeResize.Right-beforeResize.Left, h = beforeResize.Bottom-beforeResize.Top;
            if (w <= 0 || h <= 0) return;
            double dx = edgeX * (current.X-startPointer.X);
            double dy = edgeY * (current.Y-startPointer.Y);
            double desired = startZoom * (1 + (dx*w+dy*h)/(w*w+h*h));
            double scale = Math.Max(1,GetDpiForWindow(handle)/96.0);
            var area = Forms.Screen.FromRectangle(new Drawing.Rectangle(beforeResize.Left,beforeResize.Top,(int)w,(int)h)).WorkingArea;
            double availableWidth = edgeX < 0 ? beforeResize.Right-area.Left : area.Right-beforeResize.Left;
            double availableHeight = edgeY < 0 ? beforeResize.Bottom-area.Top : area.Bottom-beforeResize.Top;
            double maximum = Math.Min(availableWidth / (view.Panel.Width*scale),availableHeight / (view.Panel.Height*scale));
            ZoomTo(Math.Min(desired,Math.Max(maximum,startZoom)));
            int newW = (int)Math.Round(Width*scale), newH = (int)Math.Round(Height*scale);
            int x = edgeX < 0 ? beforeResize.Right-newW : beforeResize.Left;
            int y = edgeY < 0 ? beforeResize.Bottom-newH : beforeResize.Top;
            SetWindowPos(handle,Above,x,y,newW,newH,0x0010);
        }
        private void EndResize()
        {
            if (!resizing) return;
            resizing = false;
            if (IsMouseCaptured) ReleaseMouseCapture();
            Cursor = null; ClampToScreen(); Save();
        }
        private void OnMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                armed = false; EndResize(); Corner(e.GetPosition(this)); return;
            }
            if (resizing) { SizeFromCorner(PointToScreen(e.GetPosition(this))); return; }
            if (!armed || !IsVisible) return;
            Point p = e.GetPosition(this);
            if (Math.Abs(p.X-downPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(p.Y-downPoint.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            armed = false;
            try { DragMove(); } catch (InvalidOperationException) { }
            if (IsVisible) { ClampToScreen(); Save(); }
        }
        private void Save()
        {
            Box rect;
            if (!placed || !IsVisible || !GetWindowRect(handle,out rect)) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(location));
                File.WriteAllText(location, rect.Left.ToString(CultureInfo.InvariantCulture)+","+
                    rect.Top.ToString(CultureInfo.InvariantCulture)+","+zoom.ToString("0.######",CultureInfo.InvariantCulture));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        private void Restore()
        {
            if (handle == IntPtr.Zero) return;
            var area = Forms.Screen.PrimaryScreen.WorkingArea;
            double scale = Math.Max(1, GetDpiForWindow(handle)/96.0);
            int x = area.Right-(int)Math.Ceiling((Width+16)*scale);
            int y = area.Bottom-(int)Math.Ceiling((Height+16)*scale);
            try
            {
                if (File.Exists(location))
                {
                    string[] xy = File.ReadAllText(location).Split(',');
                    int left,top;
                    if (xy.Length >= 2 && int.TryParse(xy[0],out left) && int.TryParse(xy[1],out top))
                    {
                        foreach (var screen in Forms.Screen.AllScreens)
                            if (screen.WorkingArea.Contains(left,top)) { x = left; y = top; break; }
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            SetWindowPos(handle,Above,x,y,0,0,0x0011);
            ClampToScreen();
        }
        private void ClampToScreen()
        {
            Box rect;
            if (!GetWindowRect(handle,out rect)) return;
            var area = Forms.Screen.FromHandle(handle).WorkingArea;
            int x = Math.Max(area.Left,Math.Min(rect.Left,area.Right-(rect.Right-rect.Left)));
            int y = Math.Max(area.Top,Math.Min(rect.Top,area.Bottom-(rect.Bottom-rect.Top)));
            SetWindowPos(handle,Above,x,y,0,0,0x0011);
        }
        private void Toggle() { if (IsVisible) HidePanel(); else ShowPanel(); }
        private void HidePanel() { if (quitting) return; Save(); Hide(); }
        internal void ShowPanel()
        {
            if (quitting) return;
            if (!IsVisible) Show();
            ClampToScreen();
            meter.Refresh();
        }
        private void ExitApp() { if (!quitting) Close(); }
        protected override void OnClosed(EventArgs e)
        {
            quitting = true;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= DisplaysChanged;
            tray.Dispose(); menu.Dispose(); icon.Dispose();
            meter.Dispose();
            base.OnClosed(e);
        }
    }

    internal sealed class StrawberryMenu : Forms.ProfessionalColorTable
    {
        private static readonly Drawing.Color Milk = Drawing.Color.FromArgb(255,247,249);
        private static readonly Drawing.Color Blush = Drawing.Color.FromArgb(255,222,230);
        private static readonly Drawing.Color Edge = Drawing.Color.FromArgb(222,144,168);
        public override Drawing.Color ToolStripDropDownBackground { get { return Milk; } }
        public override Drawing.Color MenuBorder { get { return Edge; } }
        public override Drawing.Color MenuItemBorder { get { return Blush; } }
        public override Drawing.Color MenuItemSelected { get { return Blush; } }
        public override Drawing.Color MenuItemSelectedGradientBegin { get { return Blush; } }
        public override Drawing.Color MenuItemSelectedGradientEnd { get { return Blush; } }
        public override Drawing.Color SeparatorLight { get { return Milk; } }
        public override Drawing.Color SeparatorDark { get { return Drawing.Color.FromArgb(242,195,206); } }
    }
}
