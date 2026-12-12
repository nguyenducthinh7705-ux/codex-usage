using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace CodexUsage
{
    // The live tray window and the product demo both draw this artwork.
    internal sealed class TrayCard : FrameworkElement
    {
        internal const double Unit = .4, CardWidth = 800*Unit, CardHeight = 315*Unit;
        private readonly BitmapSource mascot;
        private readonly Typeface face;
        private readonly Brush milk, fruit, ink, paper;
        private readonly Pen edge, glint, rule;
        private readonly Geometry heart, star;
        private readonly FormattedText title;
        private readonly Rect titleBox;
        private FormattedText numbers;
        private Rect numberBox;
        private double tip;
        private bool below;
        internal string Readout { get; private set; }
        internal double Pointer { get { return tip; } }
        internal bool Below { get { return below; } }
        private static readonly DependencyProperty BurstProperty =
            DependencyProperty.Register("Burst",typeof(double),typeof(TrayCard),
                new FrameworkPropertyMetadata(1.0,FrameworkPropertyMetadataOptions.AffectsRender));

        private static SolidColorBrush ColorOf(uint rgb)
        {
            var b = new SolidColorBrush(Color.FromArgb((byte)(rgb>>24),(byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb));
            b.Freeze(); return b;
        }
        private static Pen Stroke(Brush b, double width)
        {
            var p = new Pen(b,width){LineJoin=PenLineJoin.Round, StartLineCap=PenLineCap.Round, EndLineCap=PenLineCap.Round};
            p.Freeze(); return p;
        }
        internal TrayCard(Dashboard dashboard)
        {
            Width=CardWidth; Height=CardHeight;
            Focusable=false; IsHitTestVisible=false;
            TextOptions.SetTextFormattingMode(this,TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(this,TextRenderingMode.Grayscale);
            RenderOptions.SetBitmapScalingMode(this,BitmapScalingMode.HighQuality);
            using (Stream ico=Assembly.GetExecutingAssembly().GetManifestResourceStream("usage.ico"))
            {
                var frames=new IconBitmapDecoder(ico,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames;
                foreach (var f in frames) if(mascot==null || f.PixelWidth>mascot.PixelWidth) mascot=f;
            }
            var number=(System.Windows.Controls.TextBlock)dashboard.Panel.FindName("TokenValue");
            face=new Typeface(number.FontFamily,number.FontStyle,number.FontWeight,number.FontStretch);
            bool contrast=SystemParameters.HighContrast;
            milk=contrast?SystemColors.WindowBrush:ColorOf(0xFFFFF6F5);
            ink=contrast?SystemColors.WindowTextBrush:ColorOf(0xFF592F46);
            fruit=contrast?ink:ColorOf(0xFFD33963);
            paper=contrast?milk:Brushes.White;
            edge=Stroke(contrast?ink:ColorOf(0xFFDA8EAA),4);
            glint=Stroke(paper,8);
            rule=Stroke(contrast?ink:ColorOf(0xFFF2C9D5),3);
            title=Label("Codex Usage",55,ink);
            titleBox=title.BuildGeometry(new Point()).Bounds;
            heart=Geometry.Parse("M 0,9 C -2,7 -12,1 -10,-5 C -9,-11 -3,-11 0,-6 C 4,-11 10,-10 10,-4 C 11,0 6,6 0,9 Z");
            star=Geometry.Parse("M 0,-11 Q 2,-2 10,0 Q 2,2 0,11 Q -2,2 -10,0 Q -2,-2 0,-11 Z");
            heart.Freeze(); star.Freeze();
            Apply(null,false);
        }
        private FormattedText Label(string s,double size,Brush color)
        {
            return new FormattedText(s,CultureInfo.GetCultureInfo("en-US"),FlowDirection.LeftToRight,face,size,color,1.0);
        }
        internal void Apply(Summary d,bool motion)
        {
            bool pending=d==null || d.Incomplete;
            string tokens=pending?"\u2014":d.ShortTokens;
            string money=pending?"\u2014":d.ValueText;
            string quota=d==null || d.Week==null?"\u2014":d.WeekText+" left";
            string line=tokens+"  |  "+money+"  |  "+quota;
            if (line==Readout) return;
            Readout=line;
            numbers=Label(line,49,fruit);
            numberBox=numbers.BuildGeometry(new Point()).Bounds;
            AutomationProperties.SetName(this,"Codex Usage, "+tokens+" tokens, estimated API value "+money+", "+quota+" this week");
            InvalidateVisual();
            if(motion) Spark();
        }
        internal void Aim(double localX,bool opensBelow)
        {
            tip=Math.Max(-336,Math.Min(336,(localX-CardWidth*.5)/Unit));
            below=opensBelow;
            InvalidateVisual();
        }
        internal void Spark()
        {
            if (!SystemParameters.ClientAreaAnimation || SystemParameters.HighContrast) return;
            var wave=new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(830)){FillBehavior=FillBehavior.Stop};
            Timeline.SetDesiredFrameRate(wave,30);
            BeginAnimation(BurstProperty,wave,HandoffBehavior.SnapshotAndReplace);
        }
        internal void Rest() { BeginAnimation(BurstProperty,null); }
        private static void Center(DrawingContext dc, FormattedText s,Rect box,double x,double y,double max)
        {
            double sc=Math.Min(1,max/Math.Max(1,box.Width));
            dc.PushTransform(new MatrixTransform(sc,0,0,sc,x,y));
            dc.DrawText(s,new Point(-box.X-box.Width*.5,-box.Y-box.Height*.5));
            dc.Pop();
        }
        internal void Paint(DrawingContext dc,double anchor,bool downFromTray,double progress)
        {
            // The tail tracks the icon, including when the card has been clamped to an edge.
            double y=downFromTray?-140:118;
            double sign=downFromTray?-1:1;
            var tail=new StreamGeometry();
            using (var path=tail.Open())
            {
                path.BeginFigure(new Point(anchor-32,y),true,true);
                path.LineTo(new Point(anchor,y+37*sign),true,false);
                path.LineTo(new Point(anchor+32,y),true,false);
            }
            tail.Freeze();
            dc.DrawRoundedRectangle(ColorOf(0x325A3651),null,new Rect(-391,-125,782,257),42,42);
            var panel=new Rect(-392,-141,784,260);
            dc.DrawGeometry(milk,glint,tail);
            dc.DrawRoundedRectangle(milk,glint,panel,42,42);
            dc.DrawRoundedRectangle(null,edge,panel,42,42);
            dc.DrawGeometry(milk,edge,tail);
            dc.DrawLine(Stroke(milk,7),new Point(anchor-27,y),new Point(anchor+27,y));
            dc.DrawImage(mascot,new Rect(-217,-113,101,101));
            Center(dc,title,titleBox,67,-61,350);
            dc.DrawLine(rule,new Point(-340,2),new Point(340,2));
            Center(dc,numbers,numberBox,0,58,697);
            if(progress>=0 && progress<1)
            {
                for (int i=0;i<5;i++)
                {
                    double t=(progress-.034*i)/.85;
                    if (t<=0 || t>=1) continue;
                    double u=1-Math.Pow(1-t,3);
                    double scale=Math.Min(1,6*t)*Math.Min(1,(1-t)*4);
                    double x=-273+(i-2)*32*u;
                    double v=32-u*(43+(2-Math.Abs(i-2))*25);
                    dc.PushOpacity(Math.Min(1,(1-t)*4));
                    dc.PushTransform(new MatrixTransform(scale,0,0,scale,x,v));
                    dc.PushTransform(new RotateTransform((i-2)*12+14*t));
                    bool pink=i==0 || i==3;
                    dc.DrawGeometry(ColorOf(pink?0xFFFF8CA7:0xFFFFD36A),Stroke(paper,4),pink?heart:star);
                    dc.DrawGeometry(null,Stroke(ColorOf(pink?0xFFD33963:0xFFBF783B),1.1),pink?heart:star);
                    dc.Pop(); dc.Pop(); dc.Pop();
                }
            }
        }
        protected override void OnRender(DrawingContext dc)
        {
            // 60 DIPs to the body centre normally. Reserve the same space for an upward tail.
            dc.PushTransform(new MatrixTransform(Unit,0,0,Unit,CardWidth/2,below?73:60));
            Paint(dc,tip,below,(double)GetValue(BurstProperty));
            dc.Pop();
        }
    }
}
