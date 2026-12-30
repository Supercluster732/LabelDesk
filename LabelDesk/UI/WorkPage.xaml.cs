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
        Board.SizeChanged+=(_,_)=>UpdateZoom();
        Board.ZoomChanged+=UpdateZoom;
        debounce.Tick+=(_,_)=>{debounce.Stop();Evaluate();};
    }
    void UpdateZoom()
    {
        ZoomLabel.Content=Board.ZoomTitle();
        RenderOptions.SetBitmapScalingMode(Board,ZoomLabel.Content.ToString()=="100%"?BitmapScalingMode.NearestNeighbor:BitmapScalingMode.Fant);
    }
    // The import choice is independent of the selected row in the queue.
    Layout? ImportTemplate=>ImportPicker.SelectedItem as Layout;
    internal void Use(Layout t)
    {
        ImportPicker.SelectedItem=t;
        desk.Tell($"新导入的照片将使用 {t.Display}，队列中的记录保留原模板。");
    }
    void ImportTemplateChanged(object sender,SelectionChangedEventArgs e)
    {
        if(refreshing)return;
        if(Current==null){Active=ImportTemplate??desk.Default;Show();}
        desk.Tell(ImportTemplate==null?"每张新照片只在已有模板中匹配，未匹配时可手选。":
            $"之后导入的照片将使用 {ImportTemplate.Display}，不改变队列中的记录。");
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
        var selected=desk.Library.Templates.FirstOrDefault(p=>p.Id==ImportTemplate?.Id);
        ImportPicker.ItemsSource=new object[]{"自动匹配已有模板"}.Concat(desk.Library.Templates).ToList();
        ImportPicker.SelectedItem=selected??ImportPicker.Items[0];
        if(Current==null)Active=selected??desk.Default;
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
        Tally.Text=$"{desk.Rows.Count} 台    ·    {ready} 可导出    ·    {waiting} 待处理"+(desk.Rows.Any(r=>r.Printed)?$"    ·    {desk.Rows.Count(r=>r.Printed)} 已提交":"");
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
        if(row==null)Active=ImportTemplate??desk.Default;
        var bound=desk.Library.Find(row?.MatchedId);
        bool archived=bound!=null&&desk.Library.Removed.Contains(bound);
        refreshing=true;
        var choices=desk.Library.Templates.ToList();
        if(archived)choices.Add(bound!);
        TemplatePicker.ItemsSource=choices;
        TemplatePicker.SelectedItem=bound;
        refreshing=false;
        EmptyPreview.Visibility=row==null&&ImportTemplate==null?Visibility.Visible:Visibility.Collapsed;
        RowTools.Visibility=row==null?Visibility.Collapsed:Visibility.Visible;
        Missing.Visibility=row is {MatchedId:null}?Visibility.Visible:Visibility.Collapsed;
        PreviewTitle.Visibility=row==null?Visibility.Visible:Visibility.Collapsed;
        PreviewTitle.Text=ImportTemplate==null?"照片预览":"模板预览  ·  "+Active.Display;
        Intro.Visibility=row==null?Visibility.Visible:Visibility.Collapsed;
        FieldScroll.Visibility=row==null?Visibility.Collapsed:Visibility.Visible;
        CropButton.IsEnabled=row?.Corners.Length==8;
        ConfirmButton.IsEnabled=row?.MatchedId!=null&&!row.Printed&&row.Aligned.Length>0&&Active.Approved;
        if(row!=last || Board.Layout!=Active) {Board.Fit();FieldScroll.ScrollToTop();}
        last=row;
        Board.Layout=row is {MatchedId:null,Width:>0,Height:>0}?new Layout{Width=row.Width,Height=row.Height}:Active;
        Board.Photo=row?.Aligned.Length>0?DeskWindow.Photo(row.Aligned):null;
        Board.PhotoOnly=row is {MatchedId:null};
        Compare.IsEnabled=Board.Photo!=null&&row?.MatchedId!=null;Compare.Content="对照原图";
        DemoTag.Visibility=row==null&&ImportTemplate!=null?Visibility.Visible:Visibility.Collapsed;
        FixRow.Visibility=row==null?Visibility.Collapsed:Visibility.Visible;
        CropCard.Visibility=Visibility.Collapsed;
        HeaderNote.Text=archived?"模板已移除，本张照片仍保留原绑定。":
            desk.Library.Templates.Count==0?"请到模板库恢复或导入模板。":
            row==null?"选择已有模板，导入照片后核对并导出 PNG。":Truncate(row.DisplayName,38);
        HeaderNote.ToolTip=row?.DisplayName;
        Populate();
        Evaluate();
        UpdateZoom();
    }
    static string Truncate(string s,int n)=>s.Length>n?s[..n]+"…":s;
    void Populate()
    {
        var s=Current;
        FieldsPanel.Children.Clear();
        if(s==null)return;
        var values=s.Values;
        bool spec=false;
        var keys=s is {MatchedId:null}?values.Keys.OrderBy(Fields.Order).ToArray():Active.Keys();
        foreach(string key in keys)
        {
            bool general=key is not ("imei1" or "sn" or "imei2" or "meid" or "eid" or "ean");
            if(FieldsPanel.Children.Count==0||general&&!spec)
            {
                FieldsPanel.Children.Add(new TextBlock{Text=general?"商品与批次":"条码数据",FontSize=12,FontWeight=FontWeights.SemiBold,
                    Foreground=(Brush)FindResource("Muted"),Margin=new Thickness(0,9,0,7)});
                spec=general;
            }
            var row=new DockPanel{Margin=new(0,0,0,6)};
            var label=new TextBlock{Text=Fields.Label(key),Width=76,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=key};
            var field=new TextBox{Text=values.GetValueOrDefault(key,""),MinHeight=30,MaxLength=512,Tag=key,IsReadOnly=s.Printed||s.MatchedId==null,
                ToolTip=key=="demo"?"原图没有演示标识时，清空后点击「已核对信息」":Fields.Label(key)+" · 点击查看原图局部"};
            if(!general)field.FontFamily=new FontFamily("Consolas");
            if(s.Alerts.ContainsKey(key)&&!s.Verified)field.BorderBrush=(Brush)FindResource("Amber");
            field.GotKeyboardFocus+=(_,_)=>CropTo(key);
            field.TextChanged+=(_,_)=>{
                if(s!=Current||s.Printed)return;
                s.Verified=false;s.Values[key]=field.Text.Trim();
                if(!s.Notes.Contains("有手工修改，请确认核对"))s.Notes.Add("有手工修改，请确认核对");
                // Block the old row immediately, even if the user switches rows
                // before the delayed preview has a chance to run.
                s.Check(desk.Library.Find(s.MatchedId));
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
            if(Current.MatchedId==null)return;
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
            if(sample&&ImportTemplate==null){Board.Image=null;Pixels.Text="600 dpi";Dimensions.Text="等待导入";}
            else if(r is {MatchedId:null}){Board.Image=null;Pixels.Text="请选择模板";Dimensions.Text="校正后照片";}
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
        if(r!=null)warning=string.Join("\n",r.Issues.Distinct().OrderByDescending(x=>x.Contains("已保留模板")||x.Contains("纸边")));
        NoticeScroll.ScrollToTop();
        bool issue=!string.IsNullOrEmpty(warning);
        RecordState.Text=sample?"待导入":r!.MatchedId==null?"待选模板":r.State;
        Badge.Background=issue?new SolidColorBrush(Color.FromRgb(255,240,214)):(Brush)FindResource("Mint");
        RecordState.Foreground=(Brush)FindResource(issue?"Amber":"Accent");
        Notice.Background=issue?new SolidColorBrush(Color.FromRgb(255,248,231)):new SolidColorBrush(Color.FromRgb(240,246,248));
        Message.Foreground=(Brush)FindResource(issue?"Amber":"Muted");
        Message.Text=sample?(ImportTemplate==null?"可自动匹配已有模板，也可以在上方指定一个模板用于整批照片。":"已指定模板。示例号码仅供预览，导入照片后会读取实际信息。"):
            r!.Aligned.Length==0?string.Join("；",r.Notes)+"。请更换照片。":
            r.MatchedId==null?(
                (r.BorderFound?"":"纸边不清，请先校正四角。")+"未匹配到已有模板，请在「本张模板」中选择。若需建立新版式，请使用左侧「制作模板」。"):
            issue?(r.Verified||!Active.Approved||r.Duplicate!=null?warning:
                warning+"\n对照原图检查后，点击「已核对信息」。"):r.Printed?"已提交作业，请在打印机端确认出纸。":
            $"已回读 {Active.Elements.Count(p=>p.Barcode)} 个条码。点击字段可查看照片局部，核对后可导出 PNG。";
        Message.ToolTip=Message.Text;
        PngButton.IsEnabled=!sample&&!issue&&Board.Image!=null;
        PngButton.ToolTip=PngButton.IsEnabled?"导出本张标签的 600 dpi 黑白 PNG":sample?"请先导入照片":"请先处理上方提示";
        ZoomTools.Visibility=EmptyPreview.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;
        BtwButton.IsEnabled=false;
        OneButton.IsEnabled=r?.Ready==true;
        UpdateCounts();
        refreshing=true;List.Items.Refresh();refreshing=false;
    }
    public async Task LoadPhotos(string[] paths)
    {
        if(paths.Length==0)return;
        issuesOnly=false;Scan? start=null;int done=0;
        var library=desk.Library.Templates.ToList();
        var selected=ImportTemplate;
        await desk.Busy("正在识别照片","启动本地识别引擎…",async token=>{
            foreach(string path in paths)
            {
                token.ThrowIfCancellationRequested();
                desk.BusyLine.Text=$"{++done} / {paths.Length}   ·   "+Path.GetFileName(path);
                Scan row;
                try{row=await Task.Run(()=>desk.Analyzer.Read(path,library,selected,token:token),token);}
                catch(OperationCanceledException){throw;}
                catch(Exception ex){row=new(){File=path,Notes={ex.Message},Uncertain=true,MatchedId=selected?.Id,MatchedRevision=selected?.Revision??0};}
                start??=row;
                desk.Rows.Add(row);
            }
            desk.Tell($"已导入 {done} 张照片  ·  选择记录，核对信息后导出 PNG");
        },true);
        Current=start??Current;Refresh();
    }
    // Rerun recognition for this row only. Keep the layout and any manual
    // perspective, unless the user explicitly picks a new layout or image.
    internal async Task Reprocess(Layout? template=null,string? file=null,double[]? corners=null,int turns=0)
    {
        var previous=Current;if(previous==null)return;
        if(previous.Printed&&!desk.Ask("该页已提交过，重新识别将解除补打保护，继续吗？")){Refresh();return;}
        if(previous.Notes.Contains("有手工修改，请确认核对")&&!desk.Ask("重新识别会替换当前记录中的手工修改，继续吗？")){Refresh();return;}
        template??=desk.Library.Find(previous.MatchedId);
        if(file==null&&corners==null&&previous.ManualCorners)
        {
            corners=previous.Corners;turns=previous.Turns;
        }
        var library=desk.Library.Templates.ToList();
        bool changed=await desk.Busy("重新识别",template==null?"仅匹配已有模板…":"保留模板  ·  "+template.Display,async token=>{
            var scan=await Task.Run(()=>desk.Analyzer.Read(file??previous.File,library,template,
                corners:corners,turns:turns,token:token),token);
            desk.Rows[desk.Rows.IndexOf(previous)]=scan;Current=scan;
        },true);
        if(changed)
        {
            issuesOnly=false;
            desk.Tell(Current?.MatchedId==null?"未匹配，请为本张照片选择已有模板。":"已更新本张照片  ·  "+desk.Library.Find(Current.MatchedId)?.Display);
        }
        Refresh();
    }
    async void TemplatePicked(object sender,SelectionChangedEventArgs e)
    {
        if(refreshing||TemplatePicker.SelectedItem is not Layout t||!IsVisible||Current==null)return;
        if(Current.MatchedId!=t.Id||Current.MatchedRevision!=t.Revision)await Reprocess(template:t);
    }
    void RowChanged(object sender,SelectionChangedEventArgs e)
    {
        if(refreshing||List.SelectedItem is not Scan s||s==Current)return;
        Current=s;Show();
    }
    async void ImportClick(object sender,RoutedEventArgs e)=>await LoadPhotos(DeskWindow.Photos(true));
    async void EmptyClick(object sender,System.Windows.Input.MouseButtonEventArgs e)=>await LoadPhotos(DeskWindow.Photos(true));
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
    async void Redo(object sender,RoutedEventArgs e)=>await Reprocess();
    async void ReplaceClick(object sender,RoutedEventArgs e)
    {
        var f=DeskWindow.Photos(false).FirstOrDefault();if(f!=null)await Reprocess(file:f);
    }
    async void AdjustCorners(object sender,RoutedEventArgs e)
    {
        if(Current==null||Current.Corners.Length!=8)return;
        try{
            var dialog=new CornerDialog(Current,Current.MatchedId==null?"仅重新匹配已有模板":"保留模板  ·  "+Active.Display){Owner=desk};
            if(dialog.ShowDialog()==true)await Reprocess(corners:dialog.Points,turns:dialog.Turns);
        }catch(Exception ex){desk.Warn(ex.Message);}
    }
    void ConfirmClick(object sender,RoutedEventArgs e)
    {
        if(Current==null||Current.Printed||Current.Aligned.Length==0)return;
        if(Current.MatchedId==null){desk.Warn("请先为本张照片选择已有模板。");return;}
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
    void ZoomIn(object s,RoutedEventArgs e)=>Board.ZoomBy(1.25);
    void ZoomOut(object s,RoutedEventArgs e)=>Board.ZoomBy(.8);
    void Fit(object s,RoutedEventArgs e)=>Board.Fit();
    void ActualZoom(object s,RoutedEventArgs e)=>Board.ActualSize();
    void SavePng(object sender,RoutedEventArgs e)
    {
        debounce.Stop();Evaluate();
        if(!PngButton.IsEnabled||Board.Image==null)return;
        if(Current!=null)desk.ExportPng(Active,Current.Values,"_单机");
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
