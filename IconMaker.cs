using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Markup;
using System.Collections.Generic;
using ShapePath = System.Windows.Shapes.Path;

class IconMaker
{
    static Brush Paint(string color)
    {
        return (Brush)new BrushConverter().ConvertFromString("#"+color);
    }
    static void Shape(DrawingContext dc, string path, string color, double line, string ink)
    {
        Pen pen = line > 0 ? new Pen(Paint(ink),line) { LineJoin=PenLineJoin.Round,StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round } : null;
        dc.DrawGeometry(color==null ? null : Paint(color),pen,Geometry.Parse(path));
    }
    static void Dot(DrawingContext dc, string fill,double x,double y,double r,double ry)
    {
        dc.DrawEllipse(Paint(fill),null,new Point(x,y),r,ry);
    }
    // Fewer, larger details at tray sizes. Match the silhouette and bow in the overlay.
    static void TrayKitten(DrawingContext g)
    {
        string head="M 4.4,14 Q 3.6,8 5,4 C 6,2 11,5 12.5,7 Q 16,6 19.5,7 Q 23,4 26.3,4 C 28,5 28,10 27.6,14 C 33,23 26.9,29 16,29 Q 1.9,29 2.4,20 Q 2.3,16 4.4,14 Z";
        Shape(g,head,"FFFBF2",4,"FFF9EE");
        Shape(g,head,"FFFBF2",1.8,"653744");
        Shape(g,"M 6.4,11 L 6.8,6.7 L 10.6,9 Z","F2A399",0,null);
        Dot(g,"FF9EAD",6.6,20,2.3,1.65);
        Dot(g,"FF9EAD",25.3,20,2.3,1.65);
        Dot(g,"4B2838",10.1,16.8,1.8,2.28);
        Dot(g,"4B2838",21.9,16.8,1.8,2.28);
        Shape(g,"M 12.5,20.5 Q 14.4,23 16,20 Q 17.7,23 19.4,20.5",null,1.45,"6F3B45");
        g.PushTransform(new RotateTransform(22,24,8));
        string bow="M 23,6 C 17,1.8 17.3,4 17.2,8 Q 16.9,14 23.5,10 L 25.2,10 Q 31.7,14.3 31,7 C 31,3 30,2 25,6 Z";
        Shape(g,bow,"FFF7F0",2.7,"FFF7F0");
        Shape(g,bow,"FF708F",1.45,"92405B");
        Dot(g,"FFC5CD",24.2,8.1,1.65,1.9);
        g.Pop();
    }
    static Grid FullKitten()
    {
        Grid panel;
        using (var stream=File.OpenRead("Panel.xaml")) panel = (Grid)XamlReader.Load(stream);
        Canvas kitten = (Canvas)panel.FindName("Kitten");
        Geometry head = (Geometry)panel.FindResource("HeadShape");
        string shape = "M 13,45 C 6,42 5.6,35.5 8.2,29.1 Q 8.6,24.2 12.8,20.8 C 12.3,16 12.5,6.5 15.4,4.7 C 18.2,3.1 25.2,7.4 29.6,11 Q 42,7.2 53.5,10.9 C 59,6 64,3.6 66.8,4.8 C 69.6,6.2 70.7,15.2 70.3,20.1 Q 75.2,25.8 75.4,30.8 C 77.7,36.8 74.5,42.9 69,45 C 60,53 23,53 13,45 Z";
        Geometry rounded=Geometry.Parse(shape);
        foreach(UIElement u in kitten.Children)
        {
            var p=u as ShapePath;
            if (p!=null && p.Data==head) p.Data=rounded;
        }
        ((Panel)kitten.Parent).Children.Remove(kitten);
        kitten.Height=56;
        kitten.VerticalAlignment=VerticalAlignment.Center;
        kitten.RenderTransformOrigin=new Point(0.5,0.5);
        kitten.RenderTransform=new ScaleTransform(1.01,1.18);
        Style style=(Style)panel.FindResource(typeof(ShapePath));
        Grid square = new Grid { Width=84,Height=84 };
        square.Resources.Add(typeof(ShapePath),style);
        square.Children.Add(kitten);
        square.Measure(new Size(84,84)); square.Arrange(new Rect(0,0,84,84)); square.UpdateLayout();
        return square;
    }
    static byte[] Draw(Grid kitten,int side)
    {
        var v=new DrawingVisual();
        using(DrawingContext dc=v.RenderOpen())
        {
            if(side<=32)
            {
                dc.PushTransform(new ScaleTransform(side/32.0,side/32.0));
                TrayKitten(dc);
                dc.Pop();
            }
            else {
                var fill=new VisualBrush(kitten) { ViewboxUnits=BrushMappingMode.Absolute,Viewbox=new Rect(0,0,84,84),Stretch=Stretch.Fill };
                dc.DrawRectangle(fill,null,new Rect(0,0,side,side));
            }
        }
        var bmp=new RenderTargetBitmap(side,side,96,96,PixelFormats.Pbgra32);
        bmp.Render(v);
        var png=new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bmp));
        using(var b=new MemoryStream()) {png.Save(b); return b.ToArray();}
    }
    [STAThread] static void Main(string[] args)
    {
        var app=new Application();
        int[] sizes={16,20,24,32,40,48,64,128,256};
        var entries=new List<byte[]>();
        var kitten=FullKitten();
        foreach(int size in sizes)
        {
            byte[] png=Draw(kitten,size);
            entries.Add(png);
            if(args.Length>1)File.WriteAllBytes(Path.Combine(args[1],"icon-"+size+".png"),png);
        }
        using(BinaryWriter output=new BinaryWriter(File.Create(args[0]))) {
            output.Write((ushort)0); output.Write((ushort)1); output.Write((ushort)sizes.Length);
            int offset=6+16*sizes.Length;
            for(int i=0;i<sizes.Length;i++) {
                output.Write((byte)sizes[i]);output.Write((byte)sizes[i]);output.Write((ushort)0);
                output.Write((ushort)1);output.Write((ushort)32);output.Write(entries[i].Length);
                output.Write(offset);offset+=entries[i].Length;
            }
            foreach(byte[] b in entries) output.Write(b);
        }
    }
}
