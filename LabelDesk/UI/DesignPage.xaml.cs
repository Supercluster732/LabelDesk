using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Input;
using LabelDesk.Vision;
using Geometry=LabelDesk.Vision.Geometry;
using LabelDesk.Printing;
using Microsoft.Win32;
namespace LabelDesk.UI;

public partial class DesignPage:UserControl
{
    readonly DeskWindow desk;
    Layout t=null!;
    Scan? source;
    Values input=[];
    List<Layout> undo=[],redo=[];
    bool dirty, fresh, switching,known=true;
    Element? Selected=>Board.Selected;
    public DesignPage(DeskWindow owner)
    {
        desk=owner;InitializeComponent();
        Board.Selection+=p=>{SetSelected(p);ObjectTab(this,new());};
        Board.BeforeEdit+=Push;
        Board.Changing+=()=>{Invalidate();};
        Board.Changed+=()=>{Invalidate();ShowProperties();};
        Board.SizeChanged+=(_,_)=>UpdateZoom();Board.ZoomChanged+=UpdateZoom;
        Board.Captured+=Cut;
    }
    public void Open(Layout layout,Scan? example,bool isNew,bool reuse=true)
    {
        source=example;t=layout.Copy();dirty=fresh=isNew;known=reuse;
        input=example?.Values.ToDictionary()??t.Sample();
        undo.Clear();redo.Clear();
        Board.Layout=t;Board.Photo=source?.Aligned.Length>0?DeskWindow.Photo(source.Aligned):null;
        Board.PhotoOnly=false;Board.RegionMode=false;
        Correct.IsEnabled=Blend.IsEnabled=CropIcon.IsEnabled=Board.Photo!=null;
        Blend.Value=Board.Photo!=null&&fresh?28:0;Percent.Text=Blend.Value+"%";Board.Overlay=Blend.Value/100;
        Board.Fit();SetSelected(t.Elements.FirstOrDefault(p=>p.NeedsReview)??t.Elements.FirstOrDefault());
        ObjectTab(this,new());Invalidate(false);
    }
    public bool AllowLeave()
    {
        if(!dirty)return true;
        var choice=MessageBox.Show(desk,"当前模板有未保存的调整，是否先保存新版本？","模板设计",MessageBoxButton.YesNoCancel,MessageBoxImage.Question);
        if(choice==MessageBoxResult.Yes)return Save(false);
        return choice==MessageBoxResult.No;
    }
    void Push()
    {
        if(t==null)return;
        undo.Add(t.Copy());if(undo.Count>45)undo.RemoveAt(0);redo.Clear();
    }
    void Restore(List<Layout> from,List<Layout> to)
    {
        if(from.Count==0)return;
        int i=Selected==null?0:t.Elements.IndexOf(Selected);
        to.Add(t.Copy());t=from[^1];from.RemoveAt(from.Count-1);
        Board.Layout=t;SetSelected(t.Elements.ElementAtOrDefault(i)??t.Elements.FirstOrDefault());Invalidate();
        if(TemplatePane.Visibility==Visibility.Visible)TemplateSettings();
    }
    void Undo(object sender,RoutedEventArgs e)=>Restore(undo,redo);
    void Redo(object sender,RoutedEventArgs e)=>Restore(redo,undo);
    void UpdateZoom()=>ZoomLabel.Content=Board.ZoomTitle();
    void ZoomIn(object s,RoutedEventArgs e)=>Board.ZoomBy(1.25);
    void ZoomOut(object s,RoutedEventArgs e)=>Board.ZoomBy(.8);
    void Fit(object s,RoutedEventArgs e)=>Board.Fit();
    void ActualZoom(object s,RoutedEventArgs e)=>Board.ActualSize();
    void BlendChanged(object sender,RoutedPropertyChangedEventArgs<double> e)
    {
        if(Board==null||Percent==null)return;
        Board.Overlay=e.NewValue/100;Percent.Text=$"{e.NewValue:0}%";Board.InvalidateVisual();
    }
    void ObjectTab(object sender,RoutedEventArgs e)
    {
        TemplatePane.Visibility=Visibility.Collapsed;ElementPane.Visibility=Visibility.Visible;
        SelectObject.Background=(Brush)FindResource("Mint");SelectTemplate.Background=Brushes.White;
        Pane.ScrollToTop();ShowProperties();
    }
    void TemplateTab(object sender,RoutedEventArgs e)
    {
        TemplatePane.Visibility=Visibility.Visible;ElementPane.Visibility=Visibility.Collapsed;
        SelectTemplate.Background=(Brush)FindResource("Mint");SelectObject.Background=Brushes.White;
        Pane.ScrollToTop();TemplateSettings();
    }
    void SetSelected(Element? p)
    {
        switching=true;
        Board.Selected=p;Select.ItemsSource=t.Elements;Select.Items.Refresh();Select.SelectedItem=p;
        switching=false;Board.InvalidateVisual();ShowProperties();
    }
    void SelectedChanged(object sender,SelectionChangedEventArgs e)
    {
        if(switching||t==null)return;
        Board.Selected=Select.SelectedItem as Element;Board.InvalidateVisual();ShowProperties();Pane.ScrollToTop();
    }
    void Invalidate(bool changed=true)
    {
        if(changed)dirty=true;
        SizeLabel.Text=t.Size;
        Caption.Text=(dirty?"●  ":"")+t.Title+"    /    v"+t.Revision+"    /    "+t.Elements.Count+" 个对象";
        UndoButton.IsEnabled=undo.Count>0;RedoButton.IsEnabled=redo.Count>0;
        int count=t.Elements.Count(p=>p.NeedsReview);
        Review.Content=$"待核对 {count}";Review.IsEnabled=count>0;
        Approve.Visibility=count>0?Visibility.Visible:Visibility.Collapsed;
        try
        {
            var raster=Render.Make(t,PreviewValues(),false);
            Board.Image=raster.Bitmap();
            Detail.Text=raster.Errors.Count>0?string.Join("；",raster.Errors.Distinct()):
                Board.RegionMode?"在照片上拖出矩形，松开后提取黑色图案。":
                count>0?"橙色虚线为待核对对象。请点击对应对象检查文字、字体或图标。":
                "拖动对象或右下角手柄  ·  方向键微调 0.1 mm  ·  按住空格平移";
            Detail.Foreground=(Brush)FindResource(raster.Errors.Count>0?"Amber":"Muted");
        }
        catch(Exception ex){Detail.Text=ex.Message;Board.Image=null;}
        Detail.ToolTip=Detail.Text;Board.InvalidateVisual();UpdateZoom();
    }
    Values PreviewValues()
    {
        var v=t.Sample();foreach(var pair in input)v[pair.Key]=pair.Value;
        return v;
    }
    void Add(Element p)
    {
        Push();t.Elements.Add(p);ObjectTab(this,new());SetSelected(p);Invalidate();
    }
    void AddText(object s,RoutedEventArgs e)=>Add(new(){Name="新文本",Content="新文本",X=2,Y=2,W=Math.Min(24,t.Width-4),H=2.3});
    void AddBar(object s,RoutedEventArgs e)=>Add(new(){Name="新条码",Kind=Kind.Code128,Content="{sn}",Prefix="S/N:",X=2.5,Y=2,W=Math.Min(37,t.Width-4),H=5,Font="Segoe UI"});
    void ShowShapes(object s,RoutedEventArgs e)
    {
        var menu=new ContextMenu{PlacementTarget=(Button)s,Placement=PlacementMode.Bottom};
        foreach(var kind in new[]{Kind.Box,Kind.Triangle})
        {
            var item=new MenuItem{Header=kind==Kind.Box?"矩形边框":"三角形"};
            item.Click+=(_,_)=>Add(new(){Name=item.Header.ToString()!,Kind=kind,X=2,Y=2,W=9,H=7,Stroke=.24});
            menu.Items.Add(item);
        }
        menu.IsOpen=true;
    }
    void ShowIcons(object s,RoutedEventArgs e)
    {
        var menu=new ContextMenu{PlacementTarget=(Button)s,Placement=PlacementMode.Bottom};
        foreach(var p in desk.Library.Templates.SelectMany(x=>x.Elements).Where(x=>x.Kind==Kind.Image).DistinctBy(x=>x.Mask))
        {
            var item=new MenuItem{Header=p.Name,Icon=new Image{Source=DeskWindow.Photo(Convert.FromBase64String(p.Mask!),40),Height=18,Width=20}};
            item.Click+=(_,_)=>{var a=p.Copy();a.X=2;a.Y=2;a.Locked=false;Add(a);};menu.Items.Add(item);
        }
        var load=new MenuItem{Header="从文件导入黑白图标…"};load.Click+=(_,_)=>{
            var file=DeskWindow.Photos(false).FirstOrDefault();if(file==null)return;
            try{
                string data=Masks.FromFile(file);
                var img=DeskWindow.Photo(Convert.FromBase64String(data));
                Add(new(){Kind=Kind.Image,X=2,Y=2,Name=Path.GetFileNameWithoutExtension(file),W=10,H=Math.Round(10d*img.PixelHeight/img.PixelWidth,2),Mask=data});
            }catch(Exception ex){desk.Warn(ex.Message);}
        };
        menu.Items.Add(load);menu.IsOpen=true;
    }
    void CaptureMask(object s,RoutedEventArgs e)
    {
        Board.RegionMode=!Board.RegionMode;Board.PhotoOnly=Board.RegionMode;
        CropIcon.Content=Board.RegionMode?"取消框选":"框选图标";Invalidate(false);
    }
    void Cut(Mark r)
    {
        if(source==null)return;Board.PhotoOnly=false;CropIcon.Content="框选图标";
        try{
            using var mat=OpenCvSharp.Cv2.ImDecode(source.Aligned,OpenCvSharp.ImreadModes.Color);
            var rect=Geometry.Pixels(r,mat,t.Width,t.Height);
            Add(new(){Kind=Kind.Image,Name="照片图标",Mask=Masks.Extract(mat,rect),X=Math.Round(r.X,2),Y=Math.Round(r.Y,2),
                W=Math.Round(r.W,2),H=Math.Round(r.H,2),Fingerprint=Masks.Fingerprint(mat,rect),NeedsReview=true});
        }catch(Exception ex){desk.Warn(ex.Message);Invalidate(false);}
    }
    void Lock(object s,RoutedEventArgs e){if(Selected is not {} p)return;Push();p.Locked=Fixed.IsChecked==true;SetSelected(p);Invalidate();}
    void Remove(object s,RoutedEventArgs e)
    {
        if(Selected is not {} p||p.Locked)return;
        Push();int i=t.Elements.IndexOf(p);t.Elements.Remove(p);
        SetSelected(t.Elements.ElementAtOrDefault(i)??t.Elements.LastOrDefault());Invalidate();
    }
    void Duplicate(object s,RoutedEventArgs e)
    {
        if(Selected is not {} p)return;
        var a=p.Copy();a.Name+=" 副本";a.Y=Math.Max(0,Math.Min(t.Height-a.TotalH,a.Y+a.TotalH+.3));a.Locked=false;Add(a);
    }
    void ReviewNext(object s,RoutedEventArgs e)
    {
        if(Selected is not {} p)p=t.Elements[0];
        int i=t.Elements.IndexOf(p);
        var next=t.Elements.Skip(i+1).Concat(t.Elements.Take(i+1)).FirstOrDefault(x=>x.NeedsReview);
        if(next!=null){SetSelected(next);ObjectTab(this,new());Board.FocusArea(Mark.Of(next));}
    }
    void ReviewAll(object s,RoutedEventArgs e)
    {
        if(!desk.Ask("请确认已对照照片检查全部橙色标记。仍存在数据错误或越界时，模板无法用于打印。"))return;
        Push();foreach(var p in t.Elements)p.NeedsReview=false;SetSelected(Selected);Invalidate();
    }
    static void Section(StackPanel dest,string name)
    {
        var title=Ui.Text(name,"MutedText");title.Margin=new(0,12,0,6);title.FontWeight=FontWeights.SemiBold;
        dest.Children.Add(title);
    }
    static void Line(StackPanel panel,string name,FrameworkElement input)
    {
        DockPanel row=new(){Margin=new(0,0,0,7)};
        var label=Ui.Text(name);label.Width=78;row.Dock(label,Dock.Left);row.Children.Add(input);panel.Children.Add(row);
    }
    TextBox EditText(string value,Action<string> change,bool numeric=false)
    {
        var inputBox=new TextBox{Text=value,MinHeight=30};
        string prev=value;
        void Apply()
        {
            string v=inputBox.Text;
            if(v==prev||switching)return;
            try{Push();change(v);prev=v;Invalidate();switching=true;Select.Items.Refresh();switching=false;}
            catch(Exception ex){inputBox.Text=prev;desk.Tell(ex.Message);}
        }
        inputBox.LostKeyboardFocus+=(_,_)=>Apply();
        inputBox.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Enter){Apply();e.Handled=true;}};
        if(numeric)inputBox.PreviewMouseWheel+=(_,e)=>{
            if(!inputBox.IsKeyboardFocused)return;
            if(double.TryParse(inputBox.Text,out double d)){inputBox.Text=Math.Round(d+(e.Delta>0?.1:-.1),2).ToString("0.##");Apply();}e.Handled=true;
        };
        return inputBox;
    }
    TextBox Num(double v,Action<double> change,double min=0,double max=300)=>
        EditText(v.ToString("0.###",CultureInfo.InvariantCulture),s=>change(Ui.Number(s,"数值",min,max)),true);
    void Pair(string left,TextBox a,string right,TextBox b)
    {
        var row=new Grid{Margin=new(0,0,0,7)};
        foreach(var v in new[]{44,-1,52,-1})row.ColumnDefinitions.Add(new ColumnDefinition{Width=v<0?new GridLength(1,GridUnitType.Star):new(v)});
        int i=0;foreach(var el in new FrameworkElement[]{Ui.Text(left),a,Ui.Text("   "+right),b}){Grid.SetColumn(el,i++);row.Children.Add(el);}
        Props.Children.Add(row);
    }
    void ShowProperties()
    {
        if(Props==null)return;
        Props.Children.Clear();
        Fixed.IsChecked=Selected?.Locked==true;
        if(Selected is not {} p){Props.Children.Add(Ui.Text("点击画布上的对象，或从上方列表选择。","MutedText"));return;}
        if(p.NeedsReview)
        {
            var confirm=Ui.Button("已对照照片，确认此对象",(_,_)=>{Push();p.NeedsReview=false;SetSelected(p);Invalidate();},"Small");
            confirm.Margin=new(0,0,0,10);Props.Children.Add(confirm);
        }
        Line(Props,"名称",EditText(p.Name,s=>p.Name=s));
        if(p.Barcode)
        {
            ComboBox types=new(){ItemsSource=new[]{"Code 128","EAN-13","QR Code"},SelectedIndex=p.Kind switch{Kind.Code128=>0,Kind.Ean13=>1,_=>2}};
            types.SelectionChanged+=(_,_)=>{
                Push();p.Kind=types.SelectedIndex switch{0=>Kind.Code128,1=>Kind.Ean13,_=>Kind.Qr};
                p.Dots=p.Kind==Kind.Code128?4:7;
                p.Caption=p.Kind!=Kind.Qr;
                ShowProperties();Invalidate();
            };Line(Props,"码制",types);
        }
        if(p.Kind==Kind.Text||p.Barcode)
        {
            var text=EditText(p.Content,s=>p.Content=s);
            text.ToolTip="用 {字段名} 引用每台手机的内容，可与固定文字组合。";
            Line(Props,p.Barcode?"编码内容":"内容",text);
            ComboBox fields=new(){ItemsSource=new[]{"选择绑定字段…"}.Concat(Fields.Titles.Select(a=>a.Value+"   {"+a.Key+"}")).ToList(),SelectedIndex=0};
            fields.SelectionChanged+=(_,_)=>{
                if(fields.SelectedIndex<=0)return;Push();
                p.Content="{"+Fields.Titles.Keys.ElementAt(fields.SelectedIndex-1)+"}";ShowProperties();Invalidate();
            };
            Line(Props,"替换内容",fields);
        }
        Section(Props,"位置和尺寸  /  mm");
        Pair("X",Num(p.X,v=>p.X=v,0,106),"Y",Num(p.Y,v=>p.Y=v));
        Pair("宽",Num(p.W,v=>p.W=v,.1,106),"高",Num(p.H,v=>p.H=v,.1));
        if(p.Barcode)
        {
            Line(Props,"模块点数",EditText(p.Dots.ToString(),s=>p.Dots=(int)Math.Round(Ui.Number(s,"模块点数",1,64))));
            var caption=new CheckBox{Content="显示下方明文",IsChecked=p.Caption};
            caption.Click+=(_,_)=>{Push();p.Caption=caption.IsChecked==true;ShowProperties();Invalidate();};
            if(p.Kind!=Kind.Qr)Props.Children.Add(caption);
            if(p.Kind==Kind.Code128&&p.Caption)
            {
                Line(Props,"明文前缀",EditText(p.Prefix,s=>p.Prefix=s));
                Pair("文字 X",Num(p.CaptionX,v=>p.CaptionX=v,-25,25),"  字 Y",Num(p.CaptionY,v=>p.CaptionY=v,-.1,25));
                Props.Children.Add(Ui.Text("明文相对条码的水平和垂直偏移，单位 mm。","MutedText"));
            }
            Props.Children.Add(Ui.Text("条码宽度按整点生成，宽度框用于限制可用空间。","MutedText"));
        }
        if(p.Kind==Kind.Text||p.Barcode&&p.Caption)
        {
            Section(Props,"字体");
            if(!string.IsNullOrEmpty(source?.FontEstimate))
            {
                var hint=Ui.Text("原照字形匹配建议\n"+source.FontEstimate,"MutedText");
                hint.Margin=new(0,0,0,8);
                hint.ToolTip="依据原照与本机字体的笔画轮廓估算。请叠加原照核对，实际输出使用下方所选字体。";
                Props.Children.Add(hint);
            }
            var fonts=new ComboBox{ItemsSource=new[]{p.Font,"Microsoft YaHei","Microsoft YaHei UI","SimHei","SimSun","Arial","Segoe UI","Consolas"}
                .Concat(Fonts.SystemFontFamilies.Select(f=>f.Source).Order()).Distinct().ToArray(),SelectedIndex=0};
            fonts.SelectionChanged+=(_,_)=>{Push();p.Font=fonts.SelectedItem.ToString()!;p.NativeFit=null;Invalidate();};
            Line(Props,"字体",fonts);
            Line(Props,"字号 mm",Num(p.TextMm,d=>{p.TextMm=d;p.NativeFit=null;},.4,50));
            var bold=new CheckBox{Content="加粗",IsChecked=p.Bold};
            bold.Click+=(_,_)=>{Push();p.Bold=bold.IsChecked==true;p.NativeFit=null;Invalidate();};
            var options=Ui.Row(bold);Props.Children.Add(options);
            if(p.Kind==Kind.Text)
            {
                var center=new CheckBox{Content="居中",IsChecked=p.Center};
                center.Click+=(_,_)=>{Push();p.Center=center.IsChecked==true;Invalidate();};options.Children.Add(center);
                var frame=new CheckBox{Content="边框",IsChecked=p.Frame};
                frame.Click+=(_,_)=>{Push();p.Frame=frame.IsChecked==true;ShowProperties();Invalidate();};options.Children.Add(frame);
            }
        }
        if(p.Kind is Kind.Triangle or Kind.Box||p.Frame)Line(Props,"线宽 mm",Num(p.Stroke,d=>p.Stroke=d,.04,5));
        if(p.Kind==Kind.Image)Props.Children.Add(Ui.Text(p.Vector==null?"透明蒙版 · 黑色区域落墨":"矢量标志 · 按输出点阵重绘","MutedText"));
    }
    void TemplateSettings()
    {
        TemplatePane.Children.Clear();
        Section(TemplatePane,"版式");
        Line(TemplatePane,"模板名称",EditText(t.Title,s=>t.Title=s.Trim()));
        Line(TemplatePane,"宽度 mm",Num(t.Width,v=>t.Width=v,10,106));
        Line(TemplatePane,"高度 mm",Num(t.Height,v=>t.Height=v,8,300));
        Line(TemplatePane,"S/N 位数",Num(t.SnLength,v=>t.SnLength=(int)v,0,80));
        TemplatePane.Children.Add(Ui.Text("S/N 位数填 0 表示不限制长度。","MutedText"));
        Section(TemplatePane,"用于自动匹配的商品规格");
        foreach(string key in Fields.SpecKeys)Line(TemplatePane,Fields.Label(key),EditText(t.Match.GetValueOrDefault(key,""),s=>{
            if(string.IsNullOrWhiteSpace(s))t.Match.Remove(key);else t.Match[key]=s.Trim();
        }));
        TemplatePane.Children.Add(Ui.Text("仅保留该款商品的已确认信息。IMEI、S/N 和日期将从每台照片重新读取。","MutedText"));
    }
    List<string> Inspect()
    {
        Library.Validate(t);
        var errors=Render.Make(t,t.Sample()).Errors;
        if(source!=null)
        {
            Library.CheckSource(t,source);
            var actual=Render.Make(t,PreviewValues());
            errors.AddRange(actual.Errors.Where(e=>!Fields.Validate(t,PreviewValues()).Contains(e)));
        }
        return errors.Distinct().ToList();
    }
    void Check(object s,RoutedEventArgs e)
    {
        try{
            var errors=Inspect();
            if(errors.Count==0)desk.Tell("通用测试数据的条码与点阵校验通过  ·  请继续核对原照片和实际内容");
            else desk.Warn(string.Join("\n",errors));
        }catch(Exception ex){desk.Warn(ex.Message);}
    }
    public bool Save(bool copy)
    {
        try
        {
            t.Approved=false;
            t.FontVersions=Render.FontVersions(t);
            var errors=Inspect();
            if(t.Elements.Any(p=>p.NeedsReview))errors.Add("仍有待核对对象");
            if(errors.Count>0&&!desk.Ask(string.Join("\n",errors.Take(7))+"\n\n该版式暂不能打印。要先保存草稿吗？"))return false;
            t.Approved=errors.Count==0;
            if(t.Approved&&fresh&&!desk.Ask("请确认已对照照片检查全部对象、日期位置和字段绑定。保存后该模板可用于打印。"))return false;
            if(copy&&!fresh)
            {
                var renamed=t.Copy();renamed.Title+=" 副本";t=desk.Library.Save(renamed,true);
            }
            else t=desk.Library.Save(t,false);
            Open(t,source,false,known);
            desk.Tell("已保存  ·  "+t.Display+"    可在模板库导出模板包和通用 BTW");
            return true;
        }catch(Exception ex){desk.Warn(ex.Message);return false;}
    }
    void SaveClick(object s,RoutedEventArgs e)=>Save(false);
    void CopyClick(object s,RoutedEventArgs e)=>Save(true);
    async void NewClick(object s,RoutedEventArgs e)=>await desk.NewFromPhoto();
    async void Rectify(object s,RoutedEventArgs e)
    {
        if(source==null)return;
        try{
            var dlg=new CornerDialog(source){Owner=desk};
            if(dlg.ShowDialog()!=true||!desk.Ask("重新识别会生成一份新草稿并替换当前画布，已保存的模板不会改动。继续吗？"))return;
            await desk.Busy("校正并重建","按调整后的四角重新识别…",async token=>{
                var photo=await Task.Run(()=>desk.Analyzer.Read(source.File,known?desk.Library.Templates:[],null,t.Width,t.Height,dlg.Points,dlg.Turns,token));
                var draft=await Task.Run(()=>Designer.Draft(photo,desk.Library.Templates,known),token);
                Open(draft,photo,true,known);
            },true);
        }catch(Exception ex){desk.Warn(ex.Message);}
    }
}


