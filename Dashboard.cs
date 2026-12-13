using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Windows.Markup;
using System.Windows.Automation;

namespace CodexUsage
{
    internal sealed class Dashboard
    {
        internal readonly Grid Panel;
        private readonly TextBlock tokens, price, week;
        private readonly ToolTip detail = new ToolTip();
        private readonly ToolTip moneyTip = new ToolTip();
        private readonly ToolTip weeklyTip = new ToolTip();
        private readonly Canvas eyes, heart, kitten;
        private readonly System.Windows.Shapes.Path smile;
        private readonly ScaleTransform blink, heartScale;
        private readonly TranslateTransform lift, rise;
        private readonly DispatcherTimer blinkClock = new DispatcherTimer(DispatcherPriority.Background);
        private readonly Random cadence = new Random();
        private DateTime lastGreeting = DateTime.MinValue;
        internal Dashboard()
        {
            using (Stream x = Assembly.GetExecutingAssembly().GetManifestResourceStream("Panel.xaml"))
                Panel = (Grid)XamlReader.Load(x);
            tokens = (TextBlock)Panel.FindName("TokenValue");
            price = (TextBlock)Panel.FindName("PriceValue");
            week = (TextBlock)Panel.FindName("WeekValue");
            Style hint = (Style)Panel.FindResource("Hint");
            detail.Style = hint;
            weeklyTip.Style = hint;
            tokens.ToolTip = detail;
            detail.Content = "Reading today's local usage";
            moneyTip.Style=hint;
            moneyTip.Content = "Today's estimated API value in USD";
            price.ToolTip = moneyTip;
            week.ToolTip = weeklyTip;
            weeklyTip.Content = "Weekly allowance remaining for this Codex account";
            kitten = (Canvas)Panel.FindName("Kitten");
            eyes = (Canvas)Panel.FindName("BrightEyes");
            smile = (System.Windows.Shapes.Path)Panel.FindName("HappyEyes");
            heart = (Canvas)Panel.FindName("PetHeart");
            blink = (ScaleTransform)Panel.FindName("Blink");
            lift = (TranslateTransform)Panel.FindName("KittenLift");
            rise = (TranslateTransform)Panel.FindName("HeartRise");
            heartScale = (ScaleTransform)Panel.FindName("HeartScale");
            // Short, occasional expressions keep the widget idle between interactions.
            blinkClock.Tick += delegate {
                if (!Panel.IsVisible || !SystemParameters.ClientAreaAnimation) { blinkClock.Stop(); return; }
                if ((DateTime.UtcNow-lastGreeting).TotalSeconds > 2)
                    Play(blink, ScaleTransform.ScaleYProperty, 0,1, 67,0.09, 108,0.09, 187,1);
                blinkClock.Interval = TimeSpan.FromMilliseconds(cadence.Next(6100,10700));
            };
            Panel.IsVisibleChanged += delegate { SetMotion(Panel.IsVisible); };
            Panel.Unloaded += delegate { SetMotion(false); };
            kitten.MouseEnter += delegate { if (Mouse.LeftButton != MouseButtonState.Pressed) Greet(); };
            kitten.MouseLeftButtonDown += delegate { Greet(); };
        }
        private void SetMotion(bool visible)
        {
            blinkClock.Stop();
            if (!visible || !SystemParameters.ClientAreaAnimation) return;
            blinkClock.Interval = TimeSpan.FromMilliseconds(cadence.Next(3400,6200));
            blinkClock.Start();
        }
        private static void Play(IAnimatable target, DependencyProperty prop, params double[] frames)
        {
            var timeline = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
            for (int i=0; i<frames.Length; i+=2)
            {
                KeyTime time = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(frames[i]));
                timeline.KeyFrames.Add(new SplineDoubleKeyFrame(frames[i+1],time,new KeySpline(0.35,0,0.32,1)));
            }
            Timeline.SetDesiredFrameRate(timeline,30);
            timeline.Freeze();
            target.BeginAnimation(prop,timeline,HandoffBehavior.SnapshotAndReplace);
        }
        internal void Greet()
        {
            if (!SystemParameters.ClientAreaAnimation || (DateTime.UtcNow-lastGreeting).TotalMilliseconds < 1000) return;
            lastGreeting=DateTime.UtcNow;
            Play(eyes,UIElement.OpacityProperty,0,1, 62,0, 890,0, 990,1);
            Play(smile,UIElement.OpacityProperty,0,0, 62,1, 890,1, 990,0);
            Play(lift,TranslateTransform.YProperty,0,0, 185,-2.7, 420,-1.5, 720,-1.75, 1000,0);
            Play(heart,UIElement.OpacityProperty,0,0, 140,1, 660,1, 1040,0);
            Play(rise,TranslateTransform.YProperty,0,13, 460,1, 1050,-5);
            Play(rise,TranslateTransform.XProperty,0,0, 440,-5, 1050,-8);
            Play(heartScale,ScaleTransform.ScaleXProperty,0,0.45, 250,1.09, 500,0.9, 1050,0.66);
            Play(heartScale,ScaleTransform.ScaleYProperty,0,0.45, 250,1.09, 500,0.9, 1050,0.66);
        }
        internal void Apply(Summary data)
        {
            string tokenText = data.Incomplete ? "\u2014" : data.ShortTokens;
            string priceText = data.Incomplete ? "\u2014" : data.ValueText;
            string full = data.Incomplete ? "Waiting for local usage" : data.TokenText + " tokens today";
            if (data.TokenPartial) full+="\nSome local usage could not be confirmed.";
            moneyTip.Content=data.PricePartial ? "Partial estimate in USD\nSome usage could not be priced." :
                "Today's estimated API value in USD";
            if (tokens.Text != tokenText) tokens.Text = tokenText;
            if (price.Text != priceText) price.Text = priceText;
            if (week.Text != data.WeekText) week.Text = data.WeekText;
            if ((string)detail.Content != full) detail.Content = full;
            AutomationProperties.SetName(tokens,"Total tokens " + (data.Incomplete ? tokenText : data.TokenText));
            AutomationProperties.SetName(price,"API value " + priceText);
            AutomationProperties.SetName(week,"Weekly remaining " + data.WeekText);
            weeklyTip.Content = data.Week == null ? "Waiting for the weekly Codex limit" : "Weekly allowance remaining for this Codex account";
        }
    }
}
