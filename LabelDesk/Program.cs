namespace LabelDesk;
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            var app=new System.Windows.Application();
            Theme(app);
            var window=new UI.DeskWindow();
            app.DispatcherUnhandledException+=(_,e)=>{
                System.Windows.MessageBox.Show(e.Exception.GetBaseException().Message,"LabelDesk · 操作未完成");
                e.Handled=true;
            };
            if(args.Length>0)window.Loaded+=async (_,_)=>await window.Work.LoadPhotos(args.Where(File.Exists).ToArray());
            return app.Run(window);
        }
        catch(Exception ex){System.Windows.MessageBox.Show(ex.GetBaseException().Message,"LabelDesk 启动失败");return 1;}
    }
    public static void Theme(System.Windows.Application app)
    {
        app.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary {Source=new Uri("pack://application:,,,/LabelDesk;component/UI/Theme.xaml")});
    }
}
