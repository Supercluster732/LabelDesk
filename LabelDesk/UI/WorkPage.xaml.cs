using LabelDesk.Printing;
using LabelDesk.Vision;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
namespace LabelDesk.UI;

public partial class WorkPage : UserControl
{
    readonly DeskWindow desk;
    readonly DispatcherTimer debounce=new(){Interval=TimeSpan.FromMilliseconds(220)};
    bool refreshing,issuesOnly;
    Scan? last;
    public Scan? Current {get;private set;}
    public Layout Active {get;private set;}
    public WorkPage(DeskWindow owner)
    {
        desk=owner;Active=desk.Default;
        InitializeComponent();
        TemplatePicker.ItemsSource=desk.Library.Templates;
        Board.SizeChanged+=(_,_)=>UpdateZoom();
        Board.ZoomChanged+=UpdateZoom;
        debounce.Tick+=(_,_)=>{debounce.Stop();Evaluate();};
    }
    void UpdateZoom()
    {
        ZoomLabel.Content=Board.ZoomTitle();
        RenderOptions.SetBitmapScalingMode(Board,ZoomLabel.Content.ToString()=="100%"?BitmapScalingMode.NearestNeighbor:BitmapScalingMode.Fant);
    }
    internal void Use(Layout t)
    {
        Active=t;
        if(Current!=null&&Current.MatchedId!=t.Id) _=Switch(t);
        else Refresh();
    }
    public void Refresh()
    {
        if(Current!=null&&!desk.Rows.Contains(Current))Current=null;
        Current??=desk.Rows.FirstOrDefault();
        var active=desk.Library.Find(Current?.MatchedId)??desk.Library.Find(Active.Id)??desk.Default;
        if(Current!=null&&active.Id==Current.MatchedId&&active.Revision!=Active.Revision&&Active.Id==active.Id)
            Current.Verified=false;
        Active=active;
        foreach(var row in desk.Rows)row.Check(desk.Library.Find(row.MatchedId));
        Scan.CheckDuplicates(desk.Rows,s=>desk.Library.Find(s.MatchedId));
        refreshing=true;
        TemplatePicker.SelectedItem=Current is {MatchedId:null}?null:Active;
        refreshing=false;
        RefreshList();
        Show();
    }
    void RefreshList()
    {
        refreshing=true;
        var list=desk.Rows.Where(s=>!issuesOnly||!s.Ready&&!s.Printed).ToList();
        if(issuesOnly&&list.Count==0){issuesOnly=false;list=desk.Rows.ToList();}
        if(issuesOnly&&Current!=null&&!list.Contains(Current))Current=list.FirstOrDefault();
        List.ItemsSource=list;List.SelectedItem=Current;
        List.Items.Refresh();
        if(Current!=null)List.ScrollIntoView(Current);
        refreshing=false;
        UpdateCounts();
    }
    void UpdateCounts()
    {
        int ready=desk.Rows.Count(r=>r.Ready),waiting=desk.Rows.Count(r=>!r.Ready&&!r.Printed);
        Tally.Text=$"{desk.Rows.Count} 台    ·    {ready} 可打印    ·    {waiting} 待处理"+(desk.Rows.Any(r=>r.Printed)?$"    ·    {desk.Rows.Count(r=>r.Printed)} 已提交":"");
        EmptyList.Visibility=desk.Rows.Count==0?Visibility.Visible:Visibility.Collapsed;
        Batch.IsEnabled=ready>0;Batch.Content=$"批量打印  ({ready})";
        Problems.Content=issuesOnly?"全部记录":"只看待处理";
        Problems.IsEnabled=waiting>0||issuesOnly;
        ClearButton.IsEnabled=desk.Rows.Count>0;RemoveButton.IsEnabled=Current!=null;
        RedoButton.IsEnabled=Current!=null;
    }
    void Show()
    {
        debounce.Stop();
        var row=Current;
        Active=desk.Library.Find(row?.MatchedId)??Active;
        refreshing=true;TemplatePicker.SelectedItem=row is {MatchedId:null}?null:Active;refreshing=false;
        if(row!=last || Board.Layout!=Active) {Board.Fit();FieldScroll.ScrollToTop();}
        last=row;
        Board.Layout=Active;
        Board.Photo=row?.Aligned.Length>0?DeskWindow.Photo(row.Aligned):null;
        Board.PhotoOnly=row is {MatchedId:null};
        Compare.IsEnabled=Board.Photo!=null&&row?.MatchedId!=null;Compare.Content="对照原图";
        DemoTag.Visibility=row==null?Visibility.Visible:Visibility.Collapsed;
        FixRow.Visibility=row==null?Visibility.Collapsed:Visibility.Visible;
        CropCard.Visibility=Visibility.Collapsed;
        HeaderNote.Text=row==null?"手机包装盒":Truncate(row.DisplayName,28);
        HeaderNote.ToolTip=row?.DisplayName;
        Populate();
        Evaluate();
        UpdateZoom();
    }
    static string Truncate(string s,int n)=>s.Length>n?s[..n]+"…":s;
    void Populate()
    {
        var s=Current;
        var values=s?.Values??Active.Sample();
        FieldsPanel.Children.Clear();
        bool spec=false;
        var keys=s is {MatchedId:null}?values.Keys.OrderBy(Fields.Order).ToArray():Active.Keys();
        foreach(string key in keys)
        {
            bool general=key is not ("imei1" or "sn" or "imei2" or "meid" or "ean");
            if(FieldsPanel.Children.Count==0||general&&!spec)
            {
                FieldsPanel.Children.Add(new TextBlock{Text=general?"商品与批次":"条码数据",FontSize=12,FontWeight=FontWeights.SemiBold,
                    Foreground=(Brush)FindResource("Muted"),Margin=new Thickness(0,9,0,7)});
                spec=general;
            }
            var row=new DockPanel{Margin=new(0,0,0,6)};
            var label=new TextBlock{Text=Fields.Label(key),Width=76,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=key};
            var field=new TextBox{Text=values.GetValueOrDefault(key,""),MinHeight=30,MaxLength=512,Tag=key,IsReadOnly=s==null||s.Printed,
                ToolTip=key=="demo"?"若原图确认没有演示标识，清空并点击确认核对":Fields.Label(key)+" · 点击查看原图局部"};
            if(!general)field.FontFamily=new FontFamily("Consolas");
            if(s?.Alerts.ContainsKey(key)==true&&!s.Verified)field.BorderBrush=(Brush)FindResource("Amber");
            field.GotKeyboardFocus+=(_,_)=>CropTo(key);
            field.TextChanged+=(_,_)=>{
                if(s==null||s!=Current||s.Printed)return;
                s.Verified=false;s.Values[key]=field.Text.Trim();
                if(!s.Notes.Contains("有手工修改，请确认核对"))s.Notes.Add("有手工修改，请确认核对");
                // Block the old row immediately, even if the user switches rows
                // before the delayed preview has a chance to run.
                s.Check(Active);
                OneButton.IsEnabled=Batch.IsEnabled=BtwButton.IsEnabled=PngButton.IsEnabled=false;
                debounce.Stop();debounce.Start();
            };
            row.Children.Add(label);row.Children.Add(field);
            FieldsPanel.Children.Add(row);
        }
        if(s is {Printed:true})
        {
            Button reset=new(){Content="重新核对并允许补打",Margin=new(0,8,0,0)};
            reset.Click+=(_,_)=>{if(desk.Ask("此前的作业可能已经出纸。确认要重新核对并允许补打吗？")){s.Printed=false;s.Verified=false;s.Notes.Add("补打前请确认核对");Refresh();}};
            FieldsPanel.Children.Add(reset);
        }
    }
    void CropTo(string key)
    {
        if(Board.Photo==null||Current==null)return;
        var region=Current.Regions.GetValueOrDefault(key);
        if(region==null)
        {
            var p=Active.Elements.FirstOrDefault(e=>e.Keys().Contains(key));
            if(p==null)return;region=Mark.Of(p);
        }
        var image=Board.Photo;
        var r=region.Expand(.85,.58);double sx=image.PixelWidth/Current.Width,sy=image.PixelHeight/Current.Height;
        int left=Math.Clamp((int)(r.X*sx),0,image.PixelWidth-1),top=Math.Clamp((int)(r.Y*sy),0,image.PixelHeight-1);
        Crop.Source=new CroppedBitmap(image,new Int32Rect(left,top,Math.Clamp((int)(r.W*sx),1,image.PixelWidth-left),Math.Clamp((int)(r.H*sy),1,image.PixelHeight-top)));
        CropCard.Visibility=Visibility.Visible;
    }
    void Evaluate()
    {
        var r=Current;bool sample=r==null;
        r?.Check(desk.Library.Find(r.MatchedId));
        Scan.CheckDuplicates(desk.Rows,s=>desk.Library.Find(s.MatchedId));
        string? warning=null;
        try
        {
            if(r is {MatchedId:null}){Board.Image=null;Pixels.Text="未匹配";Dimensions.Text="参考照片";}
            else
            {
                var raster=Render.Make(Active,r?.Values??Active.Sample());
                Board.Image=raster.Bitmap();
                if(raster.Errors.Count>0){warning=string.Join("；",raster.Errors);r?.Errors.AddRange(raster.Errors);}
                Dimensions.Text=Active.Size;Pixels.Text=$"{raster.Width} × {raster.Height} px";
            }
        }
        catch(Exception ex){Board.Image=null;warning=ex.Message;r?.Errors.Add(ex.Message);}
        Board.InvalidateVisual();
        if(r!=null)warning=string.Join("；",r.Issues.Distinct());
        bool issue=!string.IsNullOrEmpty(warning);
        RecordState.Text=sample?"示例数据":r!.State;
        Badge.Background=issue?new SolidColorBrush(Color.FromRgb(255,240,214)):(Brush)FindResource("Mint");
        RecordState.Foreground=(Brush)FindResource(issue?"Amber":"Accent");
        Notice.Background=issue?new SolidColorBrush(Color.FromRgb(255,248,231)):new SolidColorBrush(Color.FromRgb(240,246,248));
        Message.Foreground=(Brush)FindResource(issue?"Amber":"Muted");
        Message.Text=issue?warning:sample?"当前为通用模板示例，号码仅作占位。导入照片后可核对真实信息。":
            r!.Printed?"已提交作业，请在打印机端确认出纸。":$"已回读 {Active.Elements.Count(p=>p.Barcode)} 个条码。点击字段可放大对应照片区域。";
        Message.ToolTip=Message.Text;
        PngButton.IsEnabled=!issue&&Board.Image!=null;
        BtwButton.IsEnabled=Active.Approved&&!issue&&Board.Image!=null;
        BtwButton.ToolTip=sample?"导出带测试占位符的通用模板":"导出已核对的单机标签";
        OneButton.IsEnabled=r?.Ready==true;
        UpdateCounts();
        refreshing=true;List.Items.Refresh();refreshing=false;
    }
    public async Task LoadPhotos(string[] paths)
    {
        if(paths.Length==0)return;
        issuesOnly=false;Scan? start=null;int done=0;
        var library=desk.Library.Templates.ToList();
        await desk.Busy("正在识别照片","启动本地识别引擎…",async token=>{
            foreach(string path in paths)
            {
                token.ThrowIfCancellationRequested();
                desk.BusyLine.Text=$"{++done} / {paths.Length}   ·   "+Path.GetFileName(path);
                Scan row;
                try{row=await Task.Run(()=>desk.Analyzer.Read(path,library,token:token),token);}
                catch(OperationCanceledException){throw;}
                catch(Exception ex){row=new(){File=path,Notes={ex.Message},Uncertain=true};}
                start??=row;
                desk.Rows.Add(row);
            }
            desk.Tell($"本次导入 {done} 台  ·  可逐台核对后批量打印");
        },true);
        Current=start??Current;Refresh();
    }
    async Task Switch(Layout? template,string? file=null,CornerDialog? crop=null,bool auto=false)
    {
        var previous=Current;if(previous==null)return;
        if(previous.Printed&&!desk.Ask("该页已提交过，更换照片或模板后将解除补打保护，继续吗？")){Refresh();return;}
        if(previous.Notes.Contains("有手工修改，请确认核对")&&!desk.Ask("重新识别会替换当前记录中的手工修改，继续吗？")){Refresh();return;}
        bool changed=await desk.Busy("重新识别","按所选模板和照片读取字段…",async token=>{
            var scan=await Task.Run(()=>desk.Analyzer.Read(file??previous.File,desk.Library.Templates,auto?null:template,
                corners:crop?.Points,turns:crop?.Turns??0,token:token),token);
            desk.Rows[desk.Rows.IndexOf(previous)]=scan;Current=scan;
        },true);
        if(changed)issuesOnly=false;Refresh();
    }
    async void TemplatePicked(object sender,SelectionChangedEventArgs e)
    {
        if(refreshing||TemplatePicker.SelectedItem is not Layout t||!IsVisible)return;
        if(Current==null){Active=t;Show();return;}
        if(Current.MatchedId!=t.Id)await Switch(t);
    }
    void RowChanged(object sender,SelectionChangedEventArgs e)
    {
        if(refreshing||List.SelectedItem is not Scan s||s==Current)return;
        Current=s;Show();
    }
    async void ImportClick(object sender,RoutedEventArgs e)=>await LoadPhotos(DeskWindow.Photos(true));
    async void EmptyClick(object sender,System.Windows.Input.MouseButtonEventArgs e)=>await LoadPhotos(DeskWindow.Photos(true));
    async void NewClick(object sender,RoutedEventArgs e)=>await desk.NewFromPhoto(Current?.File,Current);
    void RemoveClick(object sender,RoutedEventArgs e)
    {
        if(Current==null)return;
        int i=desk.Rows.IndexOf(Current);
        desk.Rows.Remove(Current);
        Current=desk.Rows.Count==0?null:desk.Rows[Math.Min(i,desk.Rows.Count-1)];Refresh();
    }
    void ClearClick(object sender,RoutedEventArgs e)
    {
        if(!desk.Ask("清空当前队列及手工修改？原照片和保存的模板会保留。"))return;
        desk.Rows.Clear();Current=null;issuesOnly=false;Refresh();
    }
    void OnlyIssues(object sender,RoutedEventArgs e){issuesOnly=!issuesOnly;Refresh();}
    async void Redo(object sender,RoutedEventArgs e)=>await Switch(null,auto:true);
    async void ReplaceClick(object sender,RoutedEventArgs e)
    {
        var f=DeskWindow.Photos(false).FirstOrDefault();if(f!=null)await Switch(null,f,auto:true);
    }
    async void AdjustCorners(object sender,RoutedEventArgs e)
    {
        if(Current==null||Current.Corners.Length!=8)return;
        try{
            var dialog=new CornerDialog(Current){Owner=desk};
            if(dialog.ShowDialog()==true)await Switch(Active,crop:dialog);
        }catch(Exception ex){desk.Warn(ex.Message);}
    }
    void ConfirmClick(object sender,RoutedEventArgs e)
    {
        if(Current==null||Current.Printed)return;
        if(Current.MatchedId==null){desk.Warn("请先选择现有模板，或从此照片制模。");return;}
        if(Active.Keys().Contains("demo")&&!Current.Values.ContainsKey("demo"))
        {
            if(!desk.Ask("未读出演示标识。确认照片中确实没有该标识吗？"))return;
            Current.Values["demo"]="";
        }
        if(Current.Notes.Count+Current.Alerts.Count>0&&!desk.Ask("请确认已逐项对照原照片，当前号码、槽位、标识、日期及固定文字均与原图一致。校验错误仍会阻止打印。"))return;
        Current.Verified=true;debounce.Stop();Populate();Evaluate();
    }
    void ToggleView(object sender,RoutedEventArgs e)
    {
        Board.PhotoOnly=!Board.PhotoOnly;Compare.Content=Board.PhotoOnly?"返回排版":"对照原图";Board.InvalidateVisual();
    }
    void EditLayout(object sender,RoutedEventArgs e)=>desk.ShowEditor(Active,Current);
    void ZoomIn(object s,RoutedEventArgs e)=>Board.ZoomBy(1.25);
    void ZoomOut(object s,RoutedEventArgs e)=>Board.ZoomBy(.8);
    void Fit(object s,RoutedEventArgs e)=>Board.Fit();
    void ActualZoom(object s,RoutedEventArgs e)=>Board.ActualSize();
    void SavePng(object sender,RoutedEventArgs e)
    {
        debounce.Stop();Evaluate();
        if(!PngButton.IsEnabled||Board.Image==null)return;
        var path=desk.SaveAs(Active.Title+(Current==null?"_TEST":"_单机"),"600 DPI 单色点阵","png");if(path==null)return;
        try{
            var raster=Render.Make(Active,Current?.Values??Active.Sample());
            if(raster.Errors.Count!=0)throw new InvalidDataException(string.Join("；",raster.Errors));
            File.WriteAllBytes(path,raster.Png());
            desk.Tell("PNG 已导出  ·  "+path);
        }catch(Exception ex){desk.Warn(ex.Message);}
    }
    async void SaveBtw(object sender,RoutedEventArgs e)
    {
        debounce.Stop();Evaluate();
        if(BtwButton.IsEnabled)await desk.ExportBtw(Active,Current);
    }
    async void BatchClick(object sender,RoutedEventArgs e)=>await Print(true);
    async void PrintClick(object sender,RoutedEventArgs e)=>await Print(false);
    public async Task Print(bool all)
    {
        debounce.Stop();
        if(all)foreach(var item in desk.Rows)item.Check(desk.Library.Find(item.MatchedId));
        Evaluate();
        var rows=all?desk.Rows.Where(s=>s.Ready).ToList():Current is {Ready:true} row?[row]:new List<Scan>();
        if(rows.Count==0){desk.Warn("没有可打印的记录，请先导入照片并核对。");return;}
        try
        {
            var queue=WindowsPrinter.Details(desk.Printer.Queue);
            var review=new BatchDialog(rows,desk.Library,queue,all?desk.Rows.Count-rows.Count:0){Owner=desk};
            if(review.ShowDialog()!=true)return;
            rows=review.Selected;
            if(rows.Count==0)return;
            var groups=rows.GroupBy(s=>desk.Library.Find(s.MatchedId)!.Size).SelectMany(g=>g.Chunk(25)).ToList();
            string? path=null;
            if(queue.ToFile)
            {
                path=desk.SaveAs("TX610_"+DateTime.Now.ToString("yyyyMMdd_HHmmss"),"打印机指令文件","prn");
                if(path==null)return;
            }
            int completed=0;
            bool ok=await desk.Busy(queue.ToFile?"生成打印文件":"提交打印作业","正在校验点阵和驱动纸宽…",async token=>{
                foreach(var group in groups)
                {
                    string? output=path;
                    if(path!=null&&groups.Count>1)
                        output=Path.Combine(Path.GetDirectoryName(path)!,Path.GetFileNameWithoutExtension(path)+"_"+(groups.IndexOf(group)+1).ToString("000")+".prn");
                    if(output!=null&&groups.Count>1&&File.Exists(output))throw new IOException("目标已存在，请选择新名称："+output);
                    var layout=desk.Library.Find(group[0].MatchedId)!;
                    desk.BusyLine.Text=$"{completed+1} – {completed+group.Length} / {rows.Count}   ·   {layout.Size}";
                    var limits=desk.Printer;
                    await Task.Run(()=>{
                        using var driver=new WindowsPrinter(limits,layout.Width,layout.Height);
                        var jobs=group.Select(s=>Render.Make(desk.Library.Find(s.MatchedId)!,s.Values)).ToList();
                        driver.Submit(jobs,output);
                    });
                    foreach(var r in group)r.Printed=true;
                    completed+=group.Length;
                }
            });
            Refresh();
            if(ok)desk.Tell(path==null?$"已提交 {completed} 张，请在打印机端确认出纸。":$"已生成 {groups.Count} 个 PRN 文件 · "+(groups.Count>1?Path.GetDirectoryName(path):path));
            else desk.Tell($"已完成 {completed} 张，其余请核对队列后再试，切勿重复提交。");
        }
        catch(Exception ex){desk.Warn(ex.Message);}
    }
}
