using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace CodexUsage
{
    internal sealed class TrayPreview : Window
    {
        internal readonly TrayCard Card;
        private readonly TranslateTransform drift=new TranslateTransform();
        private static readonly IntPtr TopWindow=new IntPtr(-1);
        private IntPtr hwnd;
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int w,int h,uint flags);
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window,int key);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr window,int key,int flags);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(Drawing.Point point, uint flags);
        [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor,int type,out uint x,out uint y);
        internal TrayPreview(Dashboard dashboard)
        {
            Card=new TrayCard(dashboard);
            Title="Codex Usage preview";
            Width=TrayCard.CardWidth; Height=TrayCard.CardHeight;
            WindowStartupLocation=WindowStartupLocation.Manual;
            ShowInTaskbar=false; ShowActivated=false;
            Focusable=false; IsHitTestVisible=false; Topmost=true;
            WindowStyle=WindowStyle.None; ResizeMode=ResizeMode.NoResize;
            AllowsTransparency=true; Background=Brushes.Transparent;
            Card.RenderTransform=drift;
            Content=Card;
            SourceInitialized+=delegate {
                hwnd=new WindowInteropHelper(this).Handle;
                // Non-activating, click-through tool window. The tray retains pointer input.
                SetWindowLong(hwnd,-20,GetWindowLong(hwnd,-20) | 0x08000000 | 0x80 | 0x20);
            };
        }
        internal static double MonitorScale(Drawing.Point p)
        {
            uint x,y;
            if(GetDpiForMonitor(MonitorFromPoint(p,2),0,out x,out y)==0 && x>=96 && x<=768)
                return x/96.0;
            return 1;
        }
        internal static Drawing.Rectangle Position(Drawing.Rectangle limits,Drawing.Rectangle icon,double dpi,out bool below)
        {
            int w=(int)Math.Ceiling(TrayCard.CardWidth*dpi), h=(int)Math.Ceiling(TrayCard.CardHeight*dpi);
            int gap=(int)Math.Round(4*dpi), inset=(int)Math.Round(3*dpi);
            int x=icon.Left+(icon.Width-w)/2;
            int y=icon.Top-h-gap;
            below=y<limits.Top+inset && icon.Bottom+gap+h<=limits.Bottom-inset;
            if(below) y=icon.Bottom+gap;
            x=Math.Max(limits.Left+inset,Math.Min(x,limits.Right-w-inset));
            y=Math.Max(limits.Top+inset,Math.Min(y,limits.Bottom-h-inset));
            return new Drawing.Rectangle(x,y,w,h);
        }
        internal void Reveal(Drawing.Rectangle icon,bool motion)
        {
            var center=new Drawing.Point(icon.Left+icon.Width/2,icon.Top+icon.Height/2);
            double dpi=MonitorScale(center);
            bool below;
            var rect=Position(Forms.Screen.FromPoint(center).Bounds,icon,dpi,out below);
            Card.Aim((center.X-rect.Left)/dpi,below);
            if(hwnd==IntPtr.Zero) new WindowInteropHelper(this).EnsureHandle();
            SetWindowPos(hwnd,TopWindow,rect.X,rect.Y,rect.Width,rect.Height,0x210);
            if(IsVisible) return;
            if (motion && SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast)
            {
                var fade=new DoubleAnimation(.08,1,TimeSpan.FromMilliseconds(115)){FillBehavior=FillBehavior.Stop};
                var lift=new DoubleAnimation(below?-4:4,0,TimeSpan.FromMilliseconds(180)){
                    EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop
                };
                Card.BeginAnimation(OpacityProperty,fade);
                drift.BeginAnimation(TranslateTransform.YProperty,lift);
                Card.Spark();
            }
            Show();
            SetWindowPos(hwnd,TopWindow,rect.X,rect.Y,rect.Width,rect.Height,0x210);
        }
        internal void Dismiss()
        {
            if(IsVisible) Hide();
            Card.Rest();
            Card.BeginAnimation(OpacityProperty,null);
            drift.BeginAnimation(TranslateTransform.YProperty,null);
        }
    }
}
