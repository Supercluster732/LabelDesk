using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Interop;
using LabelDesk.Printing;
namespace LabelDesk.UI;

public sealed class DevicePage:UserControl
{
    readonly DeskWindow desk;
    PrinterSettings temp=new();
    readonly ComboBox picker=new();
    readonly TextBox extra=new(),dx=new(),dy=new();
    readonly CheckBox rotate=new(){Content="标签内容旋转 180°"};
    readonly TextBlock info=Ui.Text("","MutedText"),status=Ui.Text("","MutedText"),size=Ui.Text("","MutedText");
    readonly Stage view=new();
    readonly Button print;
    Layout Layout=>desk.Work.Active;
    public DevicePage(DeskWindow owner)
    {
        desk=owner;
        var grid=new Grid{Margin=new(22,0,22,16)};
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new(370)});
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new(15)});
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.RowDefinitions.Add(new RowDefinition{Height=new(76)});grid.RowDefinitions.Add(new RowDefinition());
        var heading=Ui.Text("打印设置","H");heading.FontSize=23;grid.Children.Add(heading);
        var main=new StackPanel();
        var card=new Border{Padding=new(19,15,13,17),Child=new ScrollViewer{Content=main,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new(0,0,6,0)}}.Use("Card");
        Grid.SetRow(card,1);grid.Children.Add(card);
        var sub=new DockPanel();sub.Dock(Ui.Button("刷新",(_,_)=>Refresh(),"Flat"),Dock.Right);sub.Children.Add(Ui.Text("设备与介质","H"));main.Children.Add(sub);
        picker.Margin=new(0,10,0,9);picker.SelectionChanged+=(_,_)=>Update();
        main.Children.Add(picker);status.LineHeight=20;main.Children.Add(status);
        var dialog=Ui.Button("驱动属性 · 间隙 / 速度 / 浓度",(_,_)=>Properties());
        dialog.Margin=new(0,13,0,5);main.Children.Add(dialog);
        var title=Ui.Text("位置校准","H");title.Margin=new(0,19,0,12);main.Children.Add(title);
        void Add(string name,TextBox box)
        {
            var row=new DockPanel{Margin=new(0,0,0,9)};
            var lbl=Ui.Text(name);lbl.Width=144;row.Dock(lbl,Dock.Left);row.Children.Add(box);main.Children.Add(row);
        }
        Add("纸宽补偿  /  mm",extra);Add("左右偏移  /  mm",dx);Add("上下偏移  /  mm",dy);main.Children.Add(rotate);
        var note=Ui.Text("正值向右或向下。左右均分纸宽补偿，默认 2.6 mm。耗材和驱动不同时，请先打印校准页。","MutedText");
        note.LineHeight=20;note.Margin=new(0,8,0,17);main.Children.Add(note);
        main.Children.Add(Ui.Row(Ui.Button("保存本机设置",(_,_)=>Save(),"Primary"),Ui.Button("恢复建议值",(_,_)=>{temp=new PrinterSettings();Fill();})));
        var right=new DockPanel();
        var rightCard=new Border{Child=right}.Use("Card");Grid.SetColumn(rightCard,2);Grid.SetRow(rightCard,1);grid.Children.Add(rightCard);
        var top=new DockPanel{Margin=new(17,17,17,16)};top.Dock(size,Dock.Right);top.Children.Add(Ui.Text("校准测试页","H"));right.Dock(top,Dock.Top);
        var bottom=new StackPanel{Margin=new(17)};
        info.LineHeight=20;bottom.Children.Add(info);
        var explain=Ui.Text("量取两端十字中心的横纵距离。若位置整体偏移，调整偏移值；若逐张漂移，请检查纸缝传感器。","MutedText");
        explain.Margin=new(0,9,0,12);explain.LineHeight=20;bottom.Children.Add(explain);
        print=Ui.Button("打印校准页",async(_,_)=>await Calibration(),"Primary");
        bottom.Children.Add(Ui.Row(print,Ui.Button("读取驱动范围",(_,_)=>Caps())));
        right.Dock(bottom,Dock.Bottom);right.Children.Add(view);Content=grid;
    }
    public void LoadSettings()
    {
        temp=JsonSerializer.Deserialize<PrinterSettings>(JsonSerializer.Serialize(desk.Printer))!;
        Fill();Refresh();
        view.Layout=Layout;view.Image=WindowsPrinter.Target(Layout.Width,Layout.Height).Bitmap();view.Fit();
        size.Text=Layout.Size;Caps();
    }
    void Fill()
    {
        extra.Text=temp.ExtraWidth.ToString("0.##");dx.Text=temp.OffsetX.ToString("0.##");dy.Text=temp.OffsetY.ToString("0.##");rotate.IsChecked=temp.Rotate;
    }
    void Refresh()
    {
        try{
            var devices=WindowsPrinter.Queues();
            picker.ItemsSource=devices;picker.SelectedItem=devices.FirstOrDefault(q=>q.Name==temp.Queue)??devices.FirstOrDefault();Update();
        }catch(Exception ex){status.Text=ex.Message;}
    }
    void Update()
    {
        if(picker.SelectedItem is not QueueInfo q)
        {
            status.Text="未找到 TX610 队列。仍可离线设计和识别照片。";print.IsEnabled=false;return;
        }
        print.IsEnabled=true;print.Content=q.ToFile?"生成校准 PRN":"打印校准页";
        status.Text=q.ToFile?"FILE: 仅输出指令文件，不会出纸。现场电脑请选连接实机的队列。":"当前队列已连接端口 "+q.Port+"。请核对介质后试打。";
        if(temp.Queue!=q.Name){temp.Queue=q.Name;temp.Mode=null;temp.DriverToken=null;}
    }
    void Read()
    {
        if(picker.SelectedItem is not QueueInfo q)throw new InvalidDataException("请选择 TX610 打印机");
        temp.Queue=q.Name;temp.ExtraWidth=Ui.Number(extra.Text,"纸宽补偿",0,15);
        temp.OffsetX=Ui.Number(dx.Text,"左右偏移",-20,20);temp.OffsetY=Ui.Number(dy.Text,"上下偏移",-20,20);temp.Rotate=rotate.IsChecked==true;
    }
    void Caps()
    {
        try{Read();using var printer=new WindowsPrinter(temp,Layout.Width,Layout.Height);info.Text=printer.Description;}
        catch(Exception ex){info.Text=ex.Message;}
    }
    void Properties()
    {
        try{Read();WindowsPrinter.DriverDialog(temp,Layout.Width,Layout.Height,new WindowInteropHelper(desk).Handle);Caps();}
        catch(Exception ex){desk.Warn(ex.Message);}
    }
    void Save()
    {
        try
        {
            Read();using var printer=new WindowsPrinter(temp,Layout.Width,Layout.Height);
            printer.Validate(WindowsPrinter.Target(Layout.Width,Layout.Height));
            Library.WriteJson(desk.Library.SettingsPath,temp);
            desk.Printer=PrinterSettings.Load(desk.Library.SettingsPath);desk.UpdateDevice();Caps();desk.Tell("本机打印设置已保存");
        }catch(Exception ex){desk.Warn(ex.Message);}
    }
    async Task Calibration()
    {
        try
        {
            Read();string? path=null;
            var q=WindowsPrinter.Details(temp.Queue);
            if(q.ToFile)
            {
                path=desk.SaveAs("TX610_校准","打印机指令文件","prn");if(path==null)return;
            }
            else if(!desk.Ask("向 "+q.Name+" 发送一张 "+Layout.Size+" 校准页？"))return;
            var t=Layout;
            bool ok=await desk.Busy("校准测试","使用当前参数生成单张校准页…",_=>Task.Run(()=>{
                using var printer=new WindowsPrinter(temp,t.Width,t.Height);
                printer.Submit([WindowsPrinter.Target(t.Width,t.Height)],path);
            }));
            if(ok)
            {
                if(path==null)desk.Tell("校准作业已提交，请量取十字线中心距离。");
                else{
                    using var reader=File.OpenRead(path);byte[] b=new byte[110];int n=reader.Read(b);
                    string setup=string.Join("  ·  ",Encoding.ASCII.GetString(b,0,n).Split("\r\n").Take(2));
                    info.Text="驱动输出  "+setup;desk.Tell("已生成校准指令  ·  "+path);
                }
            }
        }catch(Exception ex){desk.Warn(ex.Message);}
    }
}
