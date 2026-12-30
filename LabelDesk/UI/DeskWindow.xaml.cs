using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using Microsoft.Win32;
using LabelDesk.Printing;
using LabelDesk.Vision;
namespace LabelDesk.UI;

public partial class DeskWindow : Window
{
    internal readonly Library Library;
    internal PrinterSettings Printer;
    internal readonly Analyzer Analyzer=new();
    internal readonly WorkPage Work;
    internal readonly DesignPage Editor;
    internal readonly NewPage Maker;
    internal readonly ShelfPage Shelf;
    internal readonly DevicePage Device;
    internal readonly List<Scan> Rows=[];
    internal Layout Default=>Library.Templates.FirstOrDefault(p=>p.Approved)??Library.Templates.FirstOrDefault()??Library.Removed.First();
    CancellationTokenSource? cancel;
    public DeskWindow():this(null){}
    public DeskWindow(string? profile)
    {
        Library=new Library(profile);
        if(Library.Templates.Count==0&&Library.Removed.Count==0)throw new IOException("未找到基础模板，请完整解压程序文件夹。"+string.Join(" ",Library.Warnings));
        Printer=PrinterSettings.Load(Library.SettingsPath);
        InitializeComponent();
        var display=SystemParameters.WorkArea;
        Width=Math.Min(1420,display.Width*.94);Height=Math.Min(900,display.Height*.94);
        if(display.Width<1160||display.Height<800)WindowState=WindowState.Maximized;
        Work=new WorkPage(this);Maker=new NewPage(this);Editor=new DesignPage(this);Shelf=new ShelfPage(this);Device=new DevicePage(this);
        ShowWork();UpdateDevice();
        if(Library.Warnings.Count>0)Loaded+=(_,_)=>Warn(string.Join("\n",Library.Warnings));
    }
    internal static BitmapSource Photo(byte[] bytes,int width=0)
    {
        var b=new BitmapImage();
        using var stream=new MemoryStream(bytes);
        b.BeginInit();b.CacheOption=BitmapCacheOption.OnLoad;if(width>0)b.DecodePixelWidth=width;
        b.StreamSource=stream;b.EndInit();b.Freeze();return b;
    }
    internal void UpdateDevice()
    {
        try{var q=WindowsPrinter.Details(Printer.Queue);QueueLabel.Content=$"{q.Name}   ·   {(q.ToFile?"文件端口":q.Port)}   /   600 dpi";}
        catch{QueueLabel.Content="选择 TX610 打印机";}
    }
    internal void Tell(string s){Status.Text=s;Status.ToolTip=s;}
    internal void Warn(string s)=>MessageBox.Show(this,s,"LabelDesk",MessageBoxButton.OK,MessageBoxImage.Warning);
    internal bool Ask(string s,string title="确认操作")=>MessageBox.Show(this,s,title,MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
    internal static string[] Photos(bool multiple,string? title=null)
    {
        OpenFileDialog picker=new(){Filter="包装盒照片|*.jpg;*.jpeg;*.png;*.bmp;*.tif;*.tiff;*.webp|所有文件|*.*",Multiselect=multiple,Title=title??(multiple?"套用模板 · 每张照片一台手机":"更换当前照片 · 保留所选模板")};
        return picker.ShowDialog()==true?picker.FileNames:[];
    }
    internal static string SafeName(string name)=>string.Concat(name.Select(c=>Path.GetInvalidFileNameChars().Contains(c)?'-':c)).Trim().TrimEnd('.');
    internal string? SaveAs(string name,string type,string ext)
    {
        var dlg=new SaveFileDialog{FileName=SafeName(name),Filter=$"{type}|*.{ext}",DefaultExt="."+ext,AddExtension=true,OverwritePrompt=true};
        return dlg.ShowDialog(this)==true?dlg.FileName:null;
    }
    internal async Task<bool> Busy(string title,string line,Func<CancellationToken,Task> action,bool canStop=false)
    {
        if(cancel!=null)return false;
        cancel=new();Stop.Visibility=canStop?Visibility.Visible:Visibility.Collapsed;Stop.IsEnabled=true;
        BusyTitle.Text=title;BusyLine.Text=line;BusyPanel.Visibility=Visibility.Visible;
        NavWork.IsEnabled=NavEdit.IsEnabled=NavLibrary.IsEnabled=NavPrint.IsEnabled=PageHost.IsEnabled=false;
        try{await action(cancel.Token);return true;}
        catch(OperationCanceledException){Tell("已停止，完成的记录已保留");}
        catch(Exception ex){Tell(title+"失败");Warn(ex.GetBaseException().Message);}
        finally
        {
            cancel.Dispose();cancel=null; BusyPanel.Visibility=Visibility.Collapsed;
            NavWork.IsEnabled=NavEdit.IsEnabled=NavLibrary.IsEnabled=NavPrint.IsEnabled=PageHost.IsEnabled=true;
        }
        return false;
    }
    void StopClick(object sender,RoutedEventArgs e){cancel?.Cancel();Stop.IsEnabled=false;BusyLine.Text="正在结束当前步骤…";}
    internal bool Leave()=>cancel==null&&(PageHost.Content!=Editor||Editor.AllowLeave());
    void Navigate(UserControl page,Button nav,string status)
    {
        foreach(var btn in new[]{NavWork,NavEdit,NavLibrary,NavPrint})btn.Tag=btn==nav?"on":null;
        PageHost.Content=page;Tell(status);
    }
    internal void ShowWork()
    {
        if(!Leave())return;
        Navigate(Work,NavWork,"Ctrl + O  套用照片     ·     Ctrl + N  制作模板     ·     F1  操作指南");Work.Refresh();
    }
    internal void ShowEditor(Layout t,Scan? example=null,bool fresh=false)
    {
        if(!Leave())return;
        Navigate(Editor,NavEdit,"点选对象编辑  ·  拖动调整  ·  Ctrl + S 保存模板  ·  F1 操作指南");
        Editor.Open(t,example,fresh);
    }
    internal void ShowShelf()
    {
        if(!Leave())return;
        Navigate(Shelf,NavLibrary,"模板包包含版式和图标，单机号码与照片保留在当前工作队列");Shelf.Refresh();
    }
    internal void ShowDevice()
    {
        if(!Leave())return;
        Navigate(Device,NavPrint,"校准只影响本机打印，不改变模板中各对象的位置");Device.LoadSettings();
    }
    void WorkClick(object sender,RoutedEventArgs e)=>ShowWork();
    void EditorClick(object sender,RoutedEventArgs e){if(PageHost.Content!=Maker)ShowNew();}
    void LibraryClick(object sender,RoutedEventArgs e)=>ShowShelf();
    void DeviceClick(object sender,RoutedEventArgs e)=>ShowDevice();
    internal void HelpClick(object sender,RoutedEventArgs e)
    {
        var path=Path.Combine(AppContext.BaseDirectory,"assets","操作指南.html");
        if(File.Exists(path))Process.Start(new ProcessStartInfo(path){UseShellExecute=true});
        else Warn("请完整解压程序，帮助文件在 assets/操作指南.html");
    }
    internal void ExportPng(Layout t,Values values,string suffix)
    {
        try
        {
            var path=SaveAs(t.Title+suffix,"600 dpi 单色 PNG","png");
            if(path==null)return;
            PngOutput.Write(t,values,path);
            Tell("PNG 已导出  ·  "+path);
        }
        catch(Exception ex){Warn(ex.Message);}
    }
    // Kept for subsequent native-format work. No V2.0 UI command invokes this.
    internal async Task ExportBtw(Layout t,Scan? row)
    {
        bool generic=row==null;
        if(!generic&&(!row!.Ready&&!row.Printed||row.Errors.Count>0||row.Duplicate!=null)){Warn("请先核对单机信息。");return;}
        if(!Btw.Installed){Warn("导出 BTW 需要在本机安装 BarTender 2016 R2。独立打印和模板包不受影响。");return;}
        var path=SaveAs(t.Title+(generic?"_通用_TEST":"_单机_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")),"BarTender 可编辑文档","btw");
        if(path==null)return;
        var job=new BtwRequest(t.Copy(),generic?t.Sample():new(row!.Values),Printer.Queue,Printer.ExtraWidth,path,generic);
        await Busy("导出可编辑 BTW","通过 BarTender 创建对象，并重开检查内容…",async _=>{
            var result=await Btw.ExportAsync(job);
            Tell($"{result}  ·  {path}");
        });
    }
    internal void ExportPackage(Layout t)
    {
        try
        {
            var path=SaveAs(t.Title+"_v"+t.Revision,"LabelDesk 模板包","tlabel");
            if(path==null)return;
            Library.Export(t,path);Tell("模板包已导出  ·  "+path);
        }
        catch(Exception e){Warn(e.Message);}
    }
    internal void ShowNew(string? file=null)
    {
        if(!Leave())return;
        Navigate(Maker,NavEdit,"制作模板  ·  选择一张样图和实际尺寸  ·  Ctrl + O 打开套用队列");
        Maker.Choose(file);
    }
    async void OnFiles(object sender,DragEventArgs e)
    {
        if(cancel!=null||e.Data.GetData(DataFormats.FileDrop) is not string[] paths||paths.Length==0)return;
        if(paths.All(p=>p.EndsWith(".tlabel",StringComparison.OrdinalIgnoreCase)))
        {
            ShowShelf();if(PageHost.Content==Shelf)foreach(var p in paths)Shelf.Import(p);
        }
        else if(PageHost.Content==Maker)
        {
            if(paths.Length!=1){Tell("一次只可用一张样图制作模板。");return;}
            Maker.Choose(paths[0]);
        }
        else if(PageHost.Content==Editor)Tell("要更换制模样图，请点击「新建模板」。套用照片请到「套用模板」。");
        else {ShowWork();if(PageHost.Content==Work)await Work.LoadPhotos(paths);}
    }
    async void HotKey(object sender,KeyEventArgs e)
    {
        if(cancel!=null){if(e.Key==Key.Escape&&Stop.IsVisible)StopClick(this,e);e.Handled=true;return;}
        if(e.Key==Key.F1){HelpClick(sender,e);e.Handled=true;return;}
        if(Keyboard.Modifiers!=ModifierKeys.Control)return;
        if(e.Key==Key.O){ShowWork();if(PageHost.Content==Work)await Work.LoadPhotos(Photos(true));}
        else if(e.Key==Key.P&&PageHost.Content==Work)await Work.Print(false);
        else if(e.Key==Key.S&&PageHost.Content==Editor)Editor.Save(false);
        else if(e.Key==Key.N)ShowNew();
        else return;
        e.Handled=true;
    }
    void ClosingWindow(object? sender,CancelEventArgs e)
    {
        if(!Leave()){e.Cancel=true;if(cancel!=null)Tell("请等待正在处理的任务完成。");return;}
        if(Rows.Any(s=>!s.Printed)&&!Ask("当前队列包含未提交的照片。关闭后会清空队列，原始照片不受影响。是否关闭？")){e.Cancel=true;return;}
        Analyzer.Dispose();
    }
}
