using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LabelDesk;
using LabelDesk.UI;

internal static class Gui
{
    static void Check(bool ok,string label)
    {
        if(!ok)throw new Exception(label);
        Console.WriteLine("PASS "+label);
    }
    static void Snap(Window w,string name)
    {
        w.UpdateLayout();
        var root=(FrameworkElement)w.Content;
        var bitmap=new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth),(int)Math.Ceiling(root.ActualHeight),96,96,PixelFormats.Pbgra32);
        bitmap.Render(w);
        PngBitmapEncoder enc=new();enc.Frames.Add(BitmapFrame.Create(bitmap));
        using var file=File.Create(".work/verify/"+name+".png");enc.Save(file);
        Console.WriteLine(name+" "+root.RenderSize);
    }
    static void Click(Button button)=>button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
    public static int Run(string path)
    {
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        Program.Theme(app);
        var w=new DeskWindow(".work/verify/ui"){ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.Manual,
            ShowActivated=false,Left=-5000,Top=-4000,Width=1320,Height=850,WindowState=WindowState.Normal};
        w.Dispatcher.InvokeAsync(async ()=>{
            try
            {
                await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
                Snap(w,"desk");
                Check(w.Work.Board.Image!=null,"demo rendered");
                w.Width=1040;w.Height=700;
                await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
                Snap(w,"small");
                w.Width=1320;w.Height=850;
                await w.Work.LoadPhotos([path]);
                await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
                Snap(w,"data");
                Check(w.Rows.Count==1&&w.Work.Current!.Ready&&w.Work.OneButton.IsEnabled,"real sample ready");
                w.ShowEditor(w.Work.Active,w.Work.Current);
                await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
                Snap(w,"editor");
                Check(w.Editor.Board.Selected!=null,"editor selected");
                w.Editor.Blend.Value=50;
                Check(Math.Abs(w.Editor.Board.Overlay-.5)<.0001,"opacity");
                w.ShowShelf();Snap(w,"library");
                w.ShowDevice();Snap(w,"device");
                w.ShowWork();Check(w.Work.Current!.Ready,"page switch");
                var dlg=new CornerDialog(w.Rows[0]){ShowActivated=false,ShowInTaskbar=false,Left=-4500,Top=-3500,WindowStartupLocation=WindowStartupLocation.Manual};
                dlg.Show();Snap(dlg,"corners");dlg.Close();
                var review=new BatchDialog(w.Rows,w.Library,new("TSC TX610","TSC TX610","FILE:"),0){ShowActivated=false,ShowInTaskbar=false,Left=-4400,Top=-3200,WindowStartupLocation=WindowStartupLocation.Manual};
                review.Show();Snap(review,"batch");Check(review.Selected.Count==1,"review selection");review.Close();
                await w.Work.LoadPhotos([path]);
                Check(w.Rows.All(x=>x.Duplicate!=null)&&!w.Work.Batch.IsEnabled,"block duplicates");
                Click(w.Work.RemoveButton);
                Check(w.Work.Current!.Ready,"remove duplicate");
                w.Rows.Clear();w.Close();app.Shutdown(0);
            }
            catch(Exception ex){Console.Error.WriteLine(ex);w.Rows.Clear();app.Shutdown(2);}
        },DispatcherPriority.ApplicationIdle);
        return app.Run(w);
    }
}

