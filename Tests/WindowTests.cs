using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CodexUsage;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Linq;

class WindowTests {
 [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr window,int slot);
 [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window,int code,IntPtr wp,IntPtr lp);
 static readonly BindingFlags privateFields = BindingFlags.Instance | BindingFlags.NonPublic;
 static int checks;
 static string id="99999999-9999-9999-9999-999999999999";
 static string temp=Path.Combine(Path.GetFullPath("work"),"widget_"+Guid.NewGuid().ToString("N").Substring(0,8));
 static string location=Path.Combine(temp,"position.txt");
 static string log=Path.Combine(temp,"sessions","rollout-"+id+".jsonl");
 static string hermes=Path.Combine(temp,"hermes");
 static Overlay widget;
 static Application app;
 static int result=1;
 static T Get<T>(string name) { return (T)typeof(Overlay).GetField(name,privateFields).GetValue(widget); }
 static void Set(string name,object o) { typeof(Overlay).GetField(name,privateFields).SetValue(widget,o); }
 static object Call(string name,params object[] a) {return typeof(Overlay).GetMethod(name,privateFields).Invoke(widget,a);}
 static TextBlock Label(string name) {return (TextBlock)Get<Dashboard>("view").Panel.FindName(name);}
 static void Record(string rid,int tokens) {
    string stamp=DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'",CultureInfo.InvariantCulture);
    string payload="{\"timestamp\":\""+stamp+"\",\"ordinal\":10,\"type\":\"token_usage_record\",\"payload\":{\"thread_id\":\""+id+"\",\"response_id\":\""+rid+"\",\"model\":\"gpt-6.3-astra\",\"usage\":{\"input_tokens\":"+tokens+",\"cached_input_tokens\":0,\"output_tokens\":0,\"total_tokens\":"+tokens+"}}}\n";
    File.AppendAllText(log,payload);
 }
 static void Check(bool state,string s) {
    if (!state) throw new InvalidOperationException(s);
    Console.WriteLine("OK "+s); checks++;
 }
 static async Task Until(Func<bool> test,string label){
    var clock=Stopwatch.StartNew();
    while(!test() && clock.ElapsedMilliseconds<3500) await Task.Delay(15);
    Check(test(),label+" ("+clock.ElapsedMilliseconds+"ms)");
 }
 static Overlay NewWindow(){
    var o=new Overlay(temp,location,hermes);
    o.Opacity=0; o.IsHitTestVisible=false; o.ShowActivated=false;
    return o;
 }
 static void CheckPlacement(){
    bool valid=true;
    var screen=new Drawing.Rectangle(-2560,-210,2560,1440);
    foreach(double dpi in new[]{1,1.25,1.5,2,2.75}) {
      foreach(int x in new[]{screen.Left+8,screen.Left+551,screen.Right-32})
       foreach(int y in new[]{screen.Top+4,screen.Bottom-42}){
        bool below;
        var icon=new Drawing.Rectangle(x,y,24,24);
        var r=TrayPreview.Position(screen,icon,dpi,out below);
        valid &= screen.Contains(r) && !icon.IntersectsWith(r) && (below==(y<0));
        valid &= r.Width==(int)Math.Ceiling(TrayCard.CardWidth*dpi);
       }
    }
    Check(valid,"30 card positions at both taskbar edges and five DPI settings");
 }
 static async Task CheckTray(){
    var tray=Get<StrawberryTray>("tray");
    var preview=tray.Preview;
    preview.Opacity=0;
    var point=new Drawing.Point(600,490);
    var away=new Drawing.Point(800,510);
    CheckPlacement();
    Check(preview.Card.Readout=="1.23M  |  $19.75  |  \u2014","same numbers on the card when weekly data is unavailable");
    tray.Receive(StrawberryTray.Move,point,100);
    tray.Step(point,180);
    Check(!preview.IsVisible && tray.Tracking,"a quick pointer pass does not open a card");
    tray.Step(point,270);
    Check(preview.IsVisible && !preview.ShowActivated && !preview.ShowInTaskbar && !preview.Focusable,"hover opens the custom non-activating card");
    int styles=GetWindowLong(new WindowInteropHelper(preview).Handle,-20);
    Check((styles&0x080000A0)==0x080000A0,"preview is a click-through native tool window");
    tray.Receive(StrawberryTray.PopupClose,point,6050);
    tray.Step(point,360000);
    Check(preview.IsVisible,"Explorer timeout cannot close the card under a stationary pointer");
    tray.Apply(new Summary{Total=1307300000,Value=758.84m,Week=new Weekly{Remaining=92}});
    Check(preview.Card.Readout=="1.3073B  |  $758.84  |  92% left","full billion readout in the new card");
    tray.Step(away,360020);
    Check(!preview.IsVisible && !tray.Tracking,"moving away dismisses the preview and stops the timer");
    tray.Receive(StrawberryTray.Down,point,361000);
    tray.Step(point,361320);
    Check(preview.IsVisible,"holding on the kitten opens the preview");
    tray.Receive(StrawberryTray.Up,point,361700);
    tray.Receive(StrawberryTray.Select,point,361701);
    Check(preview.IsVisible,"long press leaves the preview visible");
    tray.Reset();
    await Task.Delay(40);
    Check(!widget.IsVisible,"long press and duplicate selection never restore a hidden overlay");
    tray.Receive(StrawberryTray.Down,point,362100);
    tray.Step(away,362180);
    tray.Receive(StrawberryTray.Up,away,362450);
    await Task.Delay(40);
    Check(!widget.IsVisible && !preview.IsVisible,"dragging away cancels the action");
    tray.Receive(StrawberryTray.Down,point,363000);
    tray.Receive(StrawberryTray.Up,point,363115);
    tray.Receive(StrawberryTray.Select,point,363117);
    await Until(()=>widget.IsVisible,"short click reveals overlay once even with two Windows messages");
    tray.Reset();
    tray.Receive(StrawberryTray.KeySelect,point,364220);
    await Until(()=>!widget.IsVisible,"keyboard activation can toggle the tray icon");
    // Exercise the actual HwndSource hook. No mouse injection or desktop capture.
    var h=new WindowInteropHelper(widget).Handle;
    SendMessage(h,StrawberryTray.Callback,IntPtr.Zero,new IntPtr((1<<16)|StrawberryTray.PopupOpen));
    Check(preview.IsVisible,"Windows rich-popup callback reaches the preview while hidden");
    tray.Reset();
    preview.Reveal(new Drawing.Rectangle(250,450,24,24),false);
 }
 [STAThread]
 static int Main(){
    AppContext.SetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges",false);
    Directory.CreateDirectory(Path.GetDirectoryName(log));
    Directory.CreateDirectory(Path.Combine(hermes,"logs"));
    File.WriteAllText(location,"160,160,1");
    Record("first",1234567);
    app = new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
    widget=NewWindow(); app.MainWindow=widget; widget.Show();
    app.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(Run));
    app.Run();
    Console.WriteLine("Window suite: "+checks+" successful, exit "+result);
    return result;
 }
 static async void Run(){
    try {
        await Until(()=>Label("TokenValue").Text=="1.23M","initial value updated in WPF");
        Check(Label("PriceValue").Text=="$19.75","correct long-context rounded dollar display");
        Check(Label("WeekValue").Text=="\u2014","unavailable quota displayed as a dash");
        var tip=(ToolTip)Label("TokenValue").ToolTip;
        Check((string)tip.Content=="1,234,567 tokens today","exact count on hover without model name");
        Check(widget.Topmost && !widget.ShowInTaskbar,"topmost tool window");
        var design=Get<Dashboard>("view");
        var panel=design.Panel;
        foreach(string n in new[]{"LabelWeek","TokenValue"}) {
            var label=Label(n);
            GlyphTypeface type;
            var face = new Typeface(label.FontFamily,label.FontStyle,label.FontWeight,label.FontStretch);
            Check(face.TryGetGlyphTypeface(out type) && type.FontUri.ToString().Contains("/fonts/nunito-"),"embedded rounded font for "+n);
        }
        var happy = (System.Windows.Shapes.Path)panel.FindName("HappyEyes");
        var guest = (Canvas)panel.FindName("PetHeart");
        var timer = (DispatcherTimer)typeof(Dashboard).GetField("blinkClock", privateFields).GetValue(design);
        if (SystemParameters.ClientAreaAnimation) {
            Check(timer.IsEnabled,"blink timer starts while visible");
            design.Greet();
            await Until(()=>guest.Opacity>0.7 && happy.Opacity>0.7,"heart and smiling eyes appear");
            await Until(()=>guest.Opacity<0.01 && happy.Opacity<0.01,"kitten returns to idle");
        }
        else Check(!timer.IsEnabled,"reduced motion preference respected");
        var sample=new Summary{Total=1155700012,Value=673.08m,Week=new Weekly{Remaining=96}};
        design.Apply(sample);panel.UpdateLayout();
        Check(Label("TokenValue").Text=="1.1557B" && Label("PriceValue").Text=="$673.08" && Label("WeekValue").Text=="96%","compact billion display, price and allowance");
        foreach (string pair in new[]{"LabelTokens/TokenValue","LabelPrice/PriceValue","LabelWeek/WeekValue"}) {
            string[] names=pair.Split('/');
            var left=Label(names[0]);var right=Label(names[1]);
            var textEnd=left.TranslatePoint(new Point(left.ActualWidth,0),panel);
            var numberStart=right.TranslatePoint(new Point(0,0),panel);
            Check(numberStart.X-textEnd.X>=6,"ample space in "+names[1]);
        }
        double ratio=panel.Width/panel.Height;
        Check((bool)Call("Corner",new Point(8,55)) && Get<int>("edgeY")==-1,"card rim is also a resize handle");
        foreach(int x in new[]{-1,1}) foreach(int y in new[]{-1,1}){
           double was=widget.ActualWidth, h=widget.ActualHeight;
           var point=new Point(x<0?5:was-5,y<0?5:h-5);
           bool hit=(bool)Call("Corner",point);
           Check(hit && Get<int>("edgeX")==x && Get<int>("edgeY")==y,"resize zone "+x+","+y);
           var first=widget.PointToScreen(new Point(0,0));var second=widget.PointToScreen(new Point(was,h));
           Set("startPointer",new Point(0,0));Set("startZoom",Get<double>("zoom"));
           Set("beforeResize",new Overlay.Box{Left=(int)first.X,Top=(int)first.Y,Right=(int)second.X,Bottom=(int)second.Y});
           Call("SizeFromCorner",new Point(x*30,y*12));
           await Task.Delay(60);
           double scale=widget.ActualWidth/was;
           Check(scale>1.03 && Math.Abs(widget.ActualHeight*ratio-widget.ActualWidth)<2,"resized widget and maintained aspect ratio");
           var fixedCorner=widget.PointToScreen(new Point(x<0?widget.ActualWidth:0,y<0?widget.ActualHeight:0));
           Check(Math.Abs(fixedCorner.X-(x<0?second.X:first.X))<=2 && Math.Abs(fixedCorner.Y-(y<0?second.Y:first.Y))<=2,"opposite corner stayed anchored");
        }
        Check(!(bool)Call("Corner",new Point(60,40)),"center can drag without resizing");
        Call("Save");var size=widget.ActualWidth;
        Check(File.Exists(location) && File.ReadAllText(location).Split(',').Length==3,"saved size and position");
        var menu=Get<Forms.ContextMenuStrip>("menu");
        Check(menu.Items[0].Text=="Hide to tray" && menu.Items[2].Text=="Exit","English tray commands");
        menu.Items[0].PerformClick(); await Until(()=>!widget.IsVisible,"Hide to tray hides overlay");
        Check(!timer.IsEnabled,"hidden overlay stops idle motion");
        await CheckTray();
        Record("second",100001);
        await Until(()=>Label("TokenValue").Text=="1.33M","background reader continues while window is hidden");
        var nativeTray=Get<StrawberryTray>("tray");
        Check(nativeTray.Preview.IsVisible && nativeTray.Preview.Card.Readout.StartsWith("1.33M  |  "+Label("PriceValue").Text),"open tray card updates on a real fixture append");
        string when=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss,fff",CultureInfo.InvariantCulture);
        File.AppendAllText(Path.Combine(hermes,"logs","agent.log"),when+
            " INFO [kitten] agent.conversation_loop: API call #1: model=gpt-6.3-astra provider=openai-codex in=99000 out=1000 total=100000 latency=0.3s cache=60000/99000 (61%) id=unique-hermes\n");
        await Until(()=>Label("TokenValue").Text=="1.43M","Hermes updates the same hidden overlay");
        Check(nativeTray.Preview.Card.Readout=="1.43M  |  $20.93  |  \u2014" && Label("PriceValue").Text=="$20.93",
              "combined tokens and API value reach the tray without changing the weekly limit");
        Check((string)tip.Content=="1,434,568 tokens today","combined count on hover with no model or separate section");
        nativeTray.Reset();
        menu.Items[0].PerformClick();await Until(()=>widget.IsVisible,"tray command restores overlay");
        for(int k=0;k<5;k++){ Call("Toggle");Call("ShowPanel"); }
        Record("third",200000); await Until(()=>Label("TokenValue").Text=="1.63M","reader survives five hide/show cycles");
        Check(Math.Abs(widget.ActualWidth-size)<=1,"zoom retained across show/hide");
        bool closed=false;
        widget.Closed+=(s,e)=>closed=true;
        menu.Items[2].PerformClick();
        await Until(()=>closed,"Exit command closed the test window and disposed its reader");
        Check(!nativeTray.Tracking && !nativeTray.Preview.IsVisible,"Exit disposes the preview and hover timer");
        widget=NewWindow(); app.MainWindow=widget; widget.Show(); await Task.Delay(120);
        Check(Math.Abs(widget.ActualWidth-size)<=1,"zoom retained after full relaunch");
        await Until(()=>widget.IsVisible && Label("TokenValue").Text=="1.63M","fresh instance reread the same combined total");
        Call("HidePanel");
        bool closedHidden=false;widget.Closed+=(s,e)=>closedHidden=true;
        var menu2=Get<Forms.ContextMenuStrip>("menu"); menu2.Items[2].PerformClick();
        await Until(()=>closedHidden,"Exit works even while hidden");
        result=0;
    } catch(Exception error) { Console.WriteLine("FAIL "+error.ToString()); }
    finally { app.Shutdown(); }
 }
}
