using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Input;
using LabelDesk.Vision;
using Geometry=LabelDesk.Vision.Geometry;
using LabelDesk.Printing;
using Path=System.IO.Path;
namespace LabelDesk.UI;

internal static class Ui
{
    internal static T Use<T>(this T element,string key)where T:FrameworkElement
    {element.SetResourceReference(FrameworkElement.StyleProperty,key);return element;}
    internal static Button Button(string text, RoutedEventHandler callback,string? style=null)
    {
        var b=new Button{Content=text,VerticalAlignment=VerticalAlignment.Center};b.Click+=callback;
        if(style!=null)b.Use(style);
        return b;
    }
    internal static TextBlock Text(string text,string? style=null)
    {
        var block=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap};
        if(style!=null)block.Use(style);return block;
    }
    internal static StackPanel Row(params FrameworkElement[] items)
    {
        StackPanel sp=new(){Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        foreach(var item in items){item.Margin=new(0,0,8,0);sp.Children.Add(item);}
        return sp;
    }
    internal static void Dock(this DockPanel p,UIElement element,Dock d){DockPanel.SetDock(element,d);p.Children.Add(element);}
    internal static double Number(string text,string label,double min,double max)
    {
        if(!double.TryParse(text.Trim().Replace('，','.').Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out double d)||
           !double.IsFinite(d)||d<min||d>max)throw new InvalidDataException($"{label} 应在 {min} 至 {max} 之间。");
        return Math.Round(d,3);
    }
}
public sealed class SizeDialog:Window
{
    public double LabelW{get;private set;}
    public double LabelH{get;private set;}
    public bool UseKnown{get;private set;}
    public SizeDialog(double w,double h)
    {
        Title="照片制模";WindowStartupLocation=WindowStartupLocation.CenterOwner;
        SizeToContent=SizeToContent.Height;ResizeMode=ResizeMode.NoResize;Width=450;Background=Brushes.White;
        StackPanel box=new(){Margin=new(24)};
        box.Children.Add(Ui.Text("设置标签实际尺寸","H"));
        var tip=Ui.Text("量取单张标签纸边的宽和高，不含底纸和标签间隙。","MutedText");
        tip.Margin=new(0,9,0,20);box.Children.Add(tip);
        TextBox inputW=new(){Width=90,Text=w.ToString("0.##")},inputH=new(){Width=90,Text=h.ToString("0.##")};
        box.Children.Add(Ui.Row(Ui.Text("宽 mm"),inputW,Ui.Text("  ×  "),Ui.Text("高 mm"),inputH));
        var reuse=new CheckBox{Content="同款匹配成功时沿用已校准的版式",IsChecked=true,Margin=new(0,20,0,22)};
        box.Children.Add(reuse);
        var ok=Ui.Button("识别并制模",(_,_)=>{
            try{
                LabelW=Ui.Number(inputW.Text,"宽度",10,106);LabelH=Ui.Number(inputH.Text,"高度",8,300);
                UseKnown=reuse.IsChecked==true;DialogResult=true;
            }catch(Exception ex){MessageBox.Show(this,ex.Message,"尺寸");}
        },"Primary");
        ok.IsDefault=true;
        var footer=Ui.Row(Ui.Button("取消",(_,_)=>DialogResult=false),ok);
        footer.HorizontalAlignment=HorizontalAlignment.Right;
        box.Children.Add(footer);Content=box;
    }
}
public sealed class CornerDialog:Window
{
    public double[] Points{get;private set;}
    public int Turns{get;private set;}
    readonly string path;
    readonly double width,height;
    BitmapSource source=null!;
    readonly Canvas overlay=new(){ClipToBounds=true,Background=new SolidColorBrush(Color.FromRgb(28,45,57))};
    readonly Image loupe=new(){Width=148,Height=148,Stretch=Stretch.Fill};
    readonly TextBlock hint=Ui.Text("拖动四个圆点，对齐标签外缘延长线的交点。");
    Rect photo;int current=-1;
    public CornerDialog(Scan s)
    {
        Title="校正标签四角";Width=Math.Min(1080,SystemParameters.WorkArea.Width*.92);Height=Math.Min(820,SystemParameters.WorkArea.Height*.92);
        MinWidth=780;MinHeight=540;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Points=s.Corners.ToArray();Turns=s.Turns;path=s.File;width=s.Width;height=s.Height;
        var box=new DockPanel{Margin=new(16)};var sidebar=new StackPanel{Width=172,Margin=new(16,0,0,0)};
        sidebar.Children.Add(Ui.Text("放大区域","H"));
        Grid glass=new(){Width=148,Height=148,Background=Brushes.White,Margin=new(0,12,0,16)};
        RenderOptions.SetBitmapScalingMode(loupe,BitmapScalingMode.NearestNeighbor);
        glass.Children.Add(loupe);glass.Children.Add(new Rectangle{Width=1,Fill=Brushes.OrangeRed});
        glass.Children.Add(new Rectangle{Height=1,Fill=Brushes.OrangeRed});
        sidebar.Children.Add(glass);sidebar.Children.Add(hint);hint.LineHeight=21;
        var tip=Ui.Text("选择角点后可用方向键逐像素移动。纸面应正向朝上。","MutedText");
        tip.Margin=new(0,12,0,14);sidebar.Children.Add(tip);
        foreach(var b in new[]{Ui.Button("顺时针旋转 90°",(_,_)=>Rotate()),Ui.Button("选择整张照片",(_,_)=>{Points=Geometry.Full;Draw();}),
                    Ui.Button("重新定位",(_,_)=>Auto())}){b.Margin=new(0,3,0,4);sidebar.Children.Add(b);}
        var action=Ui.Row(Ui.Button("取消",(_,_)=>DialogResult=false),Ui.Button("应用并重新识别",(_,_)=>DialogResult=true,"Primary"));
        action.HorizontalAlignment=HorizontalAlignment.Right;action.Margin=new(0,14,0,0);
        box.Dock(action,Dock.Bottom);box.Dock(sidebar,Dock.Right);box.Children.Add(overlay);Content=box;
        Load();
        overlay.SizeChanged+=(_,_)=>Draw();
        overlay.MouseLeftButtonDown+=(_,ev)=>{
            Point p=ev.GetPosition(overlay);
            current=Enumerable.Range(0,4).OrderBy(i=>(Pos(i)-p).Length).First();
            overlay.CaptureMouse();Move(p);
        };
        overlay.MouseMove+=(_,e)=>{if(overlay.IsMouseCaptured)Move(e.GetPosition(overlay));};
        overlay.MouseLeftButtonUp+=(_,_)=>overlay.ReleaseMouseCapture();
        PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Escape){DialogResult=false;return;}
            if(current<0||e.Key is not (Key.Right or Key.Left or Key.Up or Key.Down))return;
            var p=Pos(current);p.X+=photo.Width/source.PixelWidth*(e.Key==Key.Right?1:e.Key==Key.Left?-1:0);
            p.Y+=photo.Height/source.PixelHeight*(e.Key==Key.Down?1:e.Key==Key.Up?-1:0);Move(p);e.Handled=true;
        };
    }
    void Auto()
    {
        using var m=Geometry.Load(path,Turns);using var g=m.CvtColor(OpenCvSharp.ColorConversionCodes.BGR2GRAY);
        Points=Geometry.Find(g,Codecs.Locate(g),width/height,out bool ok);hint.Text=ok?"已自动定位，请检查四角。":"边界不清晰，请手动调整。";Draw();
    }
    void Load()
    {
        using var m=Geometry.Load(path,Turns);source=DeskWindow.Photo(Geometry.Jpg(m,97));current=0;Draw();
    }
    void Rotate()
    {
        Turns=(Turns+1)%4;
        var old=Points;
        Points=Enumerable.Range(0,4).SelectMany(i=>new[]{1-old[(i+3)%4*2+1],old[(i+3)%4*2]}).ToArray();Load();
    }
    void Move(Point p)
    {
        if(photo.Width<=0)return;
        Points[2*current]=Math.Clamp((p.X-photo.Left)/photo.Width,0,1);
        Points[2*current+1]=Math.Clamp((p.Y-photo.Top)/photo.Height,0,1);
        Draw();
    }
    Point Pos(int i)=>new(photo.X+Points[2*i]*photo.Width,photo.Y+Points[2*i+1]*photo.Height);
    void Draw()
    {
        if(overlay.ActualWidth<40||overlay.ActualHeight<40)return;
        overlay.Children.Clear();
        double k=Math.Min((overlay.ActualWidth-24)/source.PixelWidth,(overlay.ActualHeight-24)/source.PixelHeight);
        double w=source.PixelWidth*k,h=source.PixelHeight*k;
        photo=new((overlay.ActualWidth-w)/2,(overlay.ActualHeight-h)/2,w,h);
        var img=new Image{Source=source,Width=w,Height=h};Canvas.SetLeft(img,photo.X);Canvas.SetTop(img,photo.Y);overlay.Children.Add(img);
        var ring=new Polygon{Stroke=Brushes.Turquoise,StrokeThickness=2,Points=new PointCollection(Enumerable.Range(0,4).Select(Pos))};
        overlay.Children.Add(ring);
        for(int i=0;i<4;i++)
        {
            var p=Pos(i);var dot=new Ellipse{Width=17,Height=17,Stroke=Brushes.White,StrokeThickness=2,
               Fill=i==current?Brushes.OrangeRed:Brushes.Teal,Cursor=Cursors.SizeAll};
            Canvas.SetLeft(dot,p.X-8.5);Canvas.SetTop(dot,p.Y-8.5);overlay.Children.Add(dot);
        }
        if(current>=0)
        {
            int r=25;
            int x=Math.Clamp((int)Math.Round(Points[current*2]*source.PixelWidth),r,source.PixelWidth-r);
            int y=Math.Clamp((int)Math.Round(Points[current*2+1]*source.PixelHeight),r,source.PixelHeight-r);
            loupe.Source=new CroppedBitmap(source,new Int32Rect(x-r,y-r,r*2,r*2));
        }
    }
}

public sealed class BatchDialog:Window
{
    public List<Scan> Selected=>checks.Where(p=>p.Key.IsChecked==true).Select(p=>p.Value).ToList();
    readonly Dictionary<CheckBox,Scan> checks=[];
    readonly Button confirm;
    public BatchDialog(IReadOnlyList<Scan> rows,Library lib,QueueInfo queue,int excluded)
    {
        Title=queue.ToFile?"预览并生成 PRN 文件":"打印预览";
        WindowStartupLocation=WindowStartupLocation.CenterOwner;Width=790;
        Height=Math.Min(750,Math.Max(430,rows.Count*132+220));MinWidth=670;MinHeight=400;
        var root=new DockPanel{Margin=new(20)};
        var head=new StackPanel();
        head.Children.Add(Ui.Text(queue.ToFile?"文件端口 · 仅生成 PRN":"确认提交打印作业","H"));
        var sub=Ui.Text($"{queue.Name}  /  {queue.Port}     每条 1 张    ·    未选入 {excluded} 条    ·    同尺寸每 25 张一份作业","MutedText");
        sub.Margin=new(0,9,0,14);head.Children.Add(sub);root.Dock(head,Dock.Top);
        var wrap=new StackPanel();root.Children.Add(new ScrollViewer{Content=wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        confirm=Ui.Button(queue.ToFile?"生成文件":"确认打印",(_,_)=>DialogResult=true,"Primary");
        void Update(){int count=checks.Count(c=>c.Key.IsChecked==true);confirm.Content=(queue.ToFile?"生成文件":"确认打印")+$"  ·  {count} 张";confirm.IsEnabled=count>0;}
        var footer=Ui.Row(Ui.Button("全选",(_,_)=>{foreach(var c in checks.Keys.Where(c=>c.IsEnabled))c.IsChecked=true;Update();},"Flat"),
           Ui.Button("取消",(_,_)=>DialogResult=false),confirm);
        footer.HorizontalAlignment=HorizontalAlignment.Right;footer.Margin=new(0,12,0,0);
        DockPanel.SetDock(footer,Dock.Bottom);root.Children.Insert(1,footer);
        foreach(var row in rows)
        {
            var template=lib.Find(row.MatchedId)!;
            var check=new CheckBox{IsChecked=true,VerticalAlignment=VerticalAlignment.Center};
            var card=new Border{Margin=new(0,0,6,9),Padding=new(12)}.Use("Card");
            var strip=new DockPanel();
            strip.Dock(check,Dock.Left);
            var label=new Image{Width=170,Height=111,Stretch=Stretch.Uniform,Margin=new(0,0,14,0)};
            RenderOptions.SetBitmapScalingMode(label,BitmapScalingMode.Fant);
            strip.Dock(label,Dock.Left);
            var values=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
            values.Children.Add(Ui.Text(template.Title+"   /   "+template.Size));
            values.Children.Add(Ui.Text(row.DisplayName,"MutedText"));
            var key=Ui.Text(string.Join("    ",new[]{"imei1","imei2","sn"}.Where(row.Values.ContainsKey).Select(k=>Fields.Label(k)+"  "+row.Values[k])));
            key.Margin=new(0,5,0,0);values.Children.Add(key);
            var r=Render.Make(template,row.Values);
            using(var gray=r.Mat())
            using(var mini=gray.Resize(new OpenCvSharp.Size(510,Math.Max(1,(int)(510d*r.Height/r.Width))),0,0,OpenCvSharp.InterpolationFlags.Area))
                label.Source=DeskWindow.Photo(mini.ImEncode(".png"));
            if(r.Errors.Count>0){check.IsChecked=false;check.IsEnabled=false;values.Children.Add(Ui.Text(string.Join("；",r.Errors)));}
            strip.Children.Add(values);card.Child=strip;wrap.Children.Add(card);
            checks[check]=row;check.Click+=(_,_)=>Update();
        }
        Update();Content=root;
    }
}

