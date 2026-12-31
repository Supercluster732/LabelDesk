using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
    sealed record History(Layout Layout,Values Input);
    List<History> undo=[],redo=[];
    bool dirty, fresh, switching;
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
    public void Open(Layout layout,Scan? example,bool isNew)
    {
        Advanced.IsExpanded=false;
        source=example;t=layout.Copy();dirty=fresh=isNew;
        EditorTitle.Text=isNew?"新模板草稿":"编辑模板";
        input=example?.Values.ToDictionary()??[];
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
        undo.Add(new(t.Copy(),new(input)));if(undo.Count>45)undo.RemoveAt(0);redo.Clear();
    }
    void Restore(List<History> from,List<History> to)
    {
        if(from.Count==0)return;
        int i=Selected==null?0:t.Elements.IndexOf(Selected);
        to.Add(new(t.Copy(),new(input)));t=from[^1].Layout;input=from[^1].Input;from.RemoveAt(from.Count-1);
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
        Pane.ScrollToTop();TemplateSettings();UpdateReview();
    }
    void SetSelected(Element? p)
    {
        switching=true;
        if(Select.SelectedItem!=p)Advanced.IsExpanded=false;
        Board.Selected=p;Select.ItemsSource=t.Elements;Select.Items.Refresh();Select.SelectedItem=p;
        switching=false;Board.InvalidateVisual();ShowProperties();
    }
    void SelectedChanged(object sender,SelectionChangedEventArgs e)
    {
        if(switching||t==null)return;
        Advanced.IsExpanded=false;
        Board.Selected=Select.SelectedItem as Element;Board.InvalidateVisual();ShowProperties();Pane.ScrollToTop();
    }
    void Invalidate(bool changed=true)
    {
        if(changed)dirty=true;
        SizeLabel.Text=t.Size;
        Caption.Text=(dirty?"●  ":"")+t.Title+"    /    v"+t.Revision+"    /    "+t.Elements.Count+" 个对象";
        UndoButton.IsEnabled=undo.Count>0;RedoButton.IsEnabled=redo.Count>0;
        int count=t.Elements.Count(p=>p.NeedsReview);
        UpdateReview();
        try
        {
            var raster=Render.Make(t,PreviewValues(),false);
            Board.Image=raster.Bitmap();
            Detail.Text=raster.Errors.Count>0?string.Join("；",raster.Errors.Distinct()):
                Board.RegionMode?"在照片上拖出矩形，松开后提取黑色图案。":
                count>0?"橙色虚线框表示待核对。拖动「原图叠加」对齐位置，调到 0% 可查看导出效果。":
                "拖动对象或右下角手柄  ·  方向键微调 0.1 mm  ·  按住空格平移";
            Detail.Foreground=(Brush)FindResource(raster.Errors.Count>0?"Amber":"Muted");
        }
        catch(Exception ex){Detail.Text=ex.Message;Board.Image=null;}
        Detail.ToolTip=Detail.Text;Board.InvalidateVisual();UpdateZoom();
    }
    Values PreviewValues()
    {
        Values v=source==null?t.Sample():new();foreach(var pair in input)v[pair.Key]=pair.Value;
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
            using var mat=OpenCvSharp.Cv2.ImDecode(source.AnalysisImage.Length>0?source.AnalysisImage:source.Aligned,OpenCvSharp.ImreadModes.Color);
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
    void UpdateReview(string? pendingEan=null)
    {
        int count=t.Elements.Count(p=>p.NeedsReview);
        Review.Content=count>0?$"待核对 {count} ›":"已核对";
        Review.IsEnabled=count>0;
        Approve.Visibility=count>0?Visibility.Visible:Visibility.Collapsed;
        bool checking=ElementPane.Visibility==Visibility.Visible;
        bool canConfirm=checking&&Selected?.NeedsReview==true;
        bool invalid=canConfirm&&Selected is {Kind:Kind.Ean13} ean&&
            !Fields.Ean(pendingEan??ean.Resolve(PreviewValues()));
        ConfirmPart.IsEnabled=!invalid;
        ConfirmPart.Visibility=canConfirm?Visibility.Visible:Visibility.Collapsed;
        ConfirmPart.Content=count>1?"确认，继续下一项":"确认最后一项";
        Grid.SetColumn(InspectButton,canConfirm?1:0);
        Grid.SetColumnSpan(InspectButton,canConfirm?1:2);
        NextStep.Foreground=(Brush)FindResource(invalid?"Amber":"Muted");
        NextStep.Text=!checking?"改完数据后可导出 PNG。点「逐项核对」返回标签。":
            invalid?"商品码校验未通过。请核对全部 13 位数字，改好后按回车。也可点「待核对」跳过。":
            count==0?"先点「检查版式和条码」，通过后点上方「保存模板」。":
            canConfirm?"内容和位置都对就点确认。点「待核对」可先跳过。":
            "本项无需确认。点右上角「待核对」继续。";
    }
    void ConfirmCurrent(object sender,RoutedEventArgs args)
    {
        UpdateReview();
        if(!ConfirmPart.IsEnabled||Selected is not {NeedsReview:true} p)return;
        Push();p.NeedsReview=false;
        if(t.Elements.Any(x=>x.NeedsReview))ReviewNext(sender,args);
        else{SetSelected(p);Board.Fit();Pane.ScrollToTop();}
        Invalidate();
    }
    void ReviewNext(object s,RoutedEventArgs e)
    {
        if(t.Elements.Count==0)return;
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
    void Toggle(StackPanel area,string label,bool current,Action<bool> setter)
    {
        var control=new CheckBox{Content=label,IsChecked=current,Margin=new(0,3,0,7)};
        control.Click+=(_,_)=>{
            Push();setter(control.IsChecked==true);ShowProperties();Invalidate();
        };
        area.Children.Add(control);
    }
    void ShowReference(Element? part)
    {
        ReferenceImage.Source=null;
        if(part!=null&&Board.Photo is {} photo&&t.Width>0&&t.Height>0)
        {
            double sx=photo.PixelWidth/t.Width,sy=photo.PixelHeight/t.Height;
            // EAN-13 prints its leading digit outside the bar rectangle.
            double inset=part.Kind==Kind.Ean13&&part.Caption?12*part.Pitch/Render.Scale+Math.Max(0,-part.CaptionX):0;
            int left=Math.Max(0,(int)Math.Floor((part.X-Math.Max(1.2,inset))*sx));
            int top=Math.Max(0,(int)Math.Floor((part.Y-.35)*sy));
            int right=Math.Min(photo.PixelWidth,(int)Math.Ceiling((part.X+part.W+1.2)*sx));
            int bottom=Math.Min(photo.PixelHeight,(int)Math.Ceiling((part.Y+part.TotalH+.5)*sy));
            if(right>left&&bottom>top)
                ReferenceImage.Source=new CroppedBitmap(photo,new Int32Rect(left,top,right-left,bottom-top));
        }
        bool hasPhoto=ReferenceImage.Source!=null;
        ReferenceImage.Visibility=hasPhoto?Visibility.Visible:Visibility.Collapsed;
        SourceLabel.Text=part==null?"尚未选择":(hasPhoto?"原图局部":Board.Photo==null?"模板示例":"超出原图范围")+"  ·  "+part.TypeLabel;
        Instruction.Text=part?.Kind switch
        {
            Kind.Ean13 when part.Caption=>"核对 13 位商品码。第一位在条码左侧，另外 12 位在下方。数字有误可在下面修改。",
            Kind.Ean13=>"核对 13 位商品码。在「高级调整」里可以显示条码下方的号码。",
            Kind.Code128=>"逐位核对号码，留意数字 0 和字母 O。条码会随号码一起更新。",
            Kind.Qr=>"核对扫码后应读到的内容，再检查二维码的位置和大小。",
            Kind.Text=>"看文字有没有漏字，再核对标点和空格。左侧可拖动位置，字号在高级调整里。",
            Kind.Image=>"核对图标是否完整。拖动左侧选框调整位置，拖右下角调整大小。",
            null=>"点左侧文字或条码开始。也可以用左上方的按钮添加内容。",
            _=>"检查边框和内容的距离。拖动选框调整位置，拖右下角调整大小。"
        };
    }
    void ShowProperties()
    {
        if(Props==null)return;
        Props.Children.Clear();
        Fixed.IsChecked=Selected?.Locked==true;
        Basics.Children.Clear();UpdateReview();
        ShowReference(Selected);
        Advanced.IsEnabled=Selected!=null;
        if(Selected is not {} p)return;
        Line(Props,"名称",EditText(p.Name,s=>p.Name=s));
        if(p.Barcode)
        {
            ComboBox types=new(){ItemsSource=new[]{"Code 128","EAN-13","QR Code"},SelectedIndex=p.Kind switch{Kind.Code128=>0,Kind.Ean13=>1,_=>2}};
            types.SelectionChanged+=(_,_)=>{
                Push();p.Kind=types.SelectedIndex switch{0=>Kind.Code128,1=>Kind.Ean13,_=>Kind.Qr};
                p.Dots=p.Kind==Kind.Code128?4:7;p.RasterModuleDots=null;
                p.Caption=p.Kind!=Kind.Qr;p.MatrixEan=false;p.Compact128=false;
                p.RasterCaptionInsetMm=null;p.CaptionX=p.CaptionY=0;
                ShowProperties();Invalidate();
            };Line(Props,"条码类型",types);
        }
        if(p.Kind==Kind.Text||p.Barcode)
        {
            string[] keys=p.Keys().Distinct().ToArray();
            if(keys.Length==0)
            {
                Section(Basics,p.Barcode?"固定编码 · 随模板保存":"固定文字 · 随模板保存");
                var fixedText=EditText(p.Content,s=>p.Content=s);
                if(p.Kind==Kind.Ean13)fixedText.TextChanged+=(_,_)=>UpdateReview(fixedText.Text);
                fixedText.TextWrapping=TextWrapping.Wrap;fixedText.MaxHeight=98;
                fixedText.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
                Basics.Children.Add(fixedText);
                Basics.Children.Add(Ui.Text("按回车或点击输入框外查看修改。每台不同的内容请在高级调整中选字段。","MutedText"));
            }
            else
            {
                Section(Basics,source==null?"示例值 · 用于预览和测试 PNG":"本次 PNG 的内容");
                foreach(var key in keys)
                {
                    var value=EditText(PreviewValues().GetValueOrDefault(key,""),s=>input[key]=s.Trim());
                    if(p.Kind==Kind.Ean13&&p.Content=="{"+key+"}")
                        value.TextChanged+=(_,_)=>UpdateReview(value.Text.Trim());
                    Line(Basics,Fields.Label(key),value);
                    if(source?.Alerts.TryGetValue(key,out var hint)==true)
                        Basics.Children.Add(Ui.Text(hint,"MutedText"));
                }
                Basics.Children.Add(Ui.Text("按回车同步更新。这里的值只用于本次出图。","MutedText"));
                var format=EditText(p.Content,s=>p.Content=s);
                format.TextWrapping=TextWrapping.Wrap;
                Line(Props,"内容格式",format);
            }
            var fields=new ComboBox{ItemsSource=new[]{"选择要自动填入的字段…"}.Concat(Fields.Titles.Select(a=>a.Value+"   {"+a.Key+"}")).ToList(),SelectedIndex=0};
            fields.SelectionChanged+=(_,_)=>{
                if(fields.SelectedIndex<=0)return;Push();
                p.Content="{"+Fields.Titles.Keys.ElementAt(fields.SelectedIndex-1)+"}";ShowProperties();Invalidate();
            };
            Line(Props,"换用字段",fields);
            Props.Children.Add(Ui.Text("选择后会替换整项内容。花括号内的字段随照片变化，括号外的文字和标点固定。","MutedText"));
        }
        Section(Props,"位置和尺寸  /  mm");
        Props.Children.Add(Ui.Text("X 是距纸张左边的距离，Y 是距上边的距离。也可直接拖动左侧选框。","MutedText"));
        Pair("X",Num(p.X,v=>p.X=v,0,106),"Y",Num(p.Y,v=>p.Y=v));
        Pair("宽",Num(p.W,v=>p.W=v,.1,106),"高",Num(p.H,v=>p.H=v,.1));
        if(p.Barcode)
        {
            var unit=EditText(p.Pitch.ToString("0.######",CultureInfo.InvariantCulture),s=>{
                double pitch=Ui.Number(s,"模块点数",1,64);
                int dots=(int)Math.Round(pitch);
                if(pitch!=dots&&(p.Kind==Kind.Qr||pitch<3.5))
                    throw new InvalidDataException("二维码及小于 3.5 点的模块请使用整数。");
                p.Dots=dots;p.RasterModuleDots=pitch==dots?null:pitch;
            });
            unit.ToolTip="一维码按实测总宽分配整点边缘。输入整数可恢复等宽模块。二维码仅用整数。";
            Line(Props,"模块点数",unit);
            Props.Children.Add(Ui.Text("模块点数控制最细条纹的宽度。条码和原图等宽时请保持原值。","MutedText"));
            if(p.Kind==Kind.Code128)
                Toggle(Props,"紧凑编码（自动切换字符集）",p.Compact128,v=>p.Compact128=v);
            if(t.DarkBackground)
            {
                Toggle(Props,"条码区域使用白底黑条",p.Panel!=null,v=>p.Panel=v?new LightPanel(2,.2,2,.2):null);
                if(p.Panel is {} pan)
                {
                    Pair("白左",Num(pan.Left,v=>p.Panel=p.Panel! with{Left=v}),"白右",Num(pan.Right,v=>p.Panel=p.Panel! with{Right=v}));
                    Pair("白上",Num(pan.Top,v=>p.Panel=p.Panel! with{Top=v}),"白下",Num(pan.Bottom,v=>p.Panel=p.Panel! with{Bottom=v}));
                }
            }
            var caption=new CheckBox{Content="在条码下方显示号码",IsChecked=p.Caption};
            caption.Click+=(_,_)=>{Push();p.Caption=caption.IsChecked==true;ShowProperties();Invalidate();};
            if(p.Kind!=Kind.Qr)Props.Children.Add(caption);
            if(p.Kind==Kind.Code128&&p.Caption)
            {
                Line(Props,"明文前缀",EditText(p.Prefix,s=>p.Prefix=s));
                Pair("文字 X",Num(p.CaptionX,v=>{p.CaptionX=v;p.RasterCaptionInsetMm=null;ShowProperties();},-25,25),"  字 Y",Num(p.CaptionY,v=>p.CaptionY=v,-.1,25));
                var inset=EditText(p.RasterCaptionInsetMm?.ToString("0.###",CultureInfo.InvariantCulture)??"",
                    s=>p.RasterCaptionInsetMm=string.IsNullOrWhiteSpace(s)?null:Ui.Number(s,"左端距离",-25,25),true);
                Line(Props,"起笔距离",inset);
                Props.Children.Add(Ui.Text("以第一根条为基准，单位 mm。小幅修正起笔时保持右端。留空或调整文字 X 可取消。","MutedText"));
            }
            if(p.Kind==Kind.Ean13&&p.Caption)
            {
                Toggle(Props,"使用 5 × 7 点阵数字",p.MatrixEan,v=>p.MatrixEan=v);
                Line(Props,"号码 Y",Num(p.CaptionY,v=>p.CaptionY=v,-.1,25));
                if(p.MatrixEan)
                    Pair("首位 X",Num(p.CaptionX,v=>p.CaptionX=v,-3,3),"字高",Num(p.TextMm,v=>p.TextMm=v,.4,12));
            }
            Props.Children.Add(Ui.Text("条码宽度按整点生成，宽度框用于限制可用空间。","MutedText"));
        }
        if(p.Kind==Kind.Text||p.Barcode&&p.Caption&&!(p.Kind==Kind.Ean13&&p.MatrixEan))
        {
            Section(Props,"字体");
            if(!string.IsNullOrEmpty(source?.FontEstimate))
            {
                var hint=Ui.Text("原照字形匹配建议\n"+source.FontEstimate,"MutedText");
                hint.Margin=new(0,0,0,8);
                hint.ToolTip="依据原照与可用字体的笔画轮廓估算。请叠加原照核对，实际输出使用下方所选字体。";
                Props.Children.Add(hint);
            }
            var fonts=new ComboBox{ItemsSource=new[]{p.Font,Render.HarmonyFamily,"Microsoft YaHei","Microsoft YaHei UI","SimHei","SimSun","Arial","Segoe UI","Consolas"}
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
        TemplatePane.Children.Add(Ui.Text("尺寸和底色会随模板保存。向下滚动可修改本次 PNG 的数据和自动匹配条件。","MutedText"));
        Section(TemplatePane,"模板名称与实际纸张尺寸");
        Line(TemplatePane,"模板名称",EditText(t.Title,s=>t.Title=s.Trim()));
        Line(TemplatePane,"宽度 mm",Num(t.Width,v=>t.Width=v,10,106));
        Line(TemplatePane,"高度 mm",Num(t.Height,v=>t.Height=v,8,300));
        Toggle(TemplatePane,"深色底、浅色文字和图标",t.DarkBackground,v=>t.DarkBackground=v);
        Line(TemplatePane,"S/N 位数",Num(t.SnLength,v=>t.SnLength=(int)v,0,80));
        TemplatePane.Children.Add(Ui.Text("S/N 位数填 0 表示不限制长度。","MutedText"));
        Section(TemplatePane,"当前 PNG 的字段值");
        TemplatePane.Children.Add(Ui.Text("修改会同步到所有关联的文字和条码。这里的输入不会随模板包保存。","MutedText"));
        foreach(var key in t.Keys())
            Line(TemplatePane,Fields.Label(key),EditText(PreviewValues().GetValueOrDefault(key,""),s=>input[key]=s.Trim()));
        Section(TemplatePane,"用于自动匹配的商品规格");
        TemplatePane.Children.Add(Ui.Text("套用照片时，程序用以下信息选择模板。填写这款产品共用的规格。","MutedText"));
        foreach(string key in Fields.SpecKeys)Line(TemplatePane,Fields.Label(key),EditText(t.Match.GetValueOrDefault(key,""),s=>{
            if(string.IsNullOrWhiteSpace(s))t.Match.Remove(key);else t.Match[key]=s.Trim();
        }));
        TemplatePane.Children.Add(Ui.Text("仅保留该款商品的已确认信息。IMEI、S/N、EID 和日期将从每台照片重新读取。","MutedText"));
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
            var edited=input;
            Open(t,source,false);
            input=edited;ShowProperties();
            Invalidate(false);
            desk.Tell("已保存  ·  "+t.Display+"    可以直接导出 PNG 或到模板库导出模板包");
            return true;
        }catch(Exception ex){desk.Warn(ex.Message);return false;}
    }
    internal Values ExportValues()=>PreviewValues();
    void ExportPng(object s,RoutedEventArgs e)
    {
        var suffix=source==null?"_TEST":t.Elements.Any(p=>p.NeedsReview)||!source.BorderFound?"_校样":"_单机";
        desk.ExportPng(t,ExportValues(),suffix);
    }
    void SaveClick(object s,RoutedEventArgs e)=>Save(false);
    void CopyClick(object s,RoutedEventArgs e)=>Save(true);
    void NewClick(object s,RoutedEventArgs e)=>desk.ShowNew();
    async void Rectify(object s,RoutedEventArgs e)
    {
        if(source==null)return;
        try
        {
            var dlg=new CornerDialog(source,"只校正参考照片，保留画布上的对象和位置"){Owner=desk};
            if(dlg.ShowDialog()==true)await CorrectReference(dlg.Points,dlg.Turns);
        }
        catch(Exception ex){desk.Warn(ex.Message);}
    }
    internal async Task CorrectReference(double[] points,int turns)
    {
        if(source==null)return;
        var original=source;
        if(await desk.Busy("校正参考图","保留当前模板与手工调整，只更新参考图…",async token=>
        {
            var photo=await Task.Run(()=>desk.Analyzer.Read(original.File,[],t,t.Width,t.Height,points,turns,token),token);
            source=photo;Board.Photo=DeskWindow.Photo(photo.Aligned);
            // Leave any manually edited fields alone.
            foreach(var (key,value) in photo.Values)
                if(!input.TryGetValue(key,out var saved)||saved==original.Values.GetValueOrDefault(key))input[key]=value;
            if(Blend.Value==0)Blend.Value=35;
            if(TemplatePane.Visibility==Visibility.Visible)TemplateSettings();else ShowProperties();
            Invalidate(false);
        },true))desk.Tell("已校正参考图，保留原版式和手动修改。请核对照片与文字。");
    }
}
