using System.Windows;
using System.Windows.Controls;
using LabelDesk.Vision;

namespace LabelDesk.UI;

public partial class NewPage:UserControl
{
    readonly DeskWindow desk;
    string? file;
    public NewPage(DeskWindow owner){desk=owner;InitializeComponent();}
    void ShelfClick(object sender,RoutedEventArgs e)=>desk.ShowShelf();
    void Pick(object sender,RoutedEventArgs e)
    {
        if(DeskWindow.Photos(false,"选择一张用于制作新模板的样图").FirstOrDefault() is {} path)Choose(path);
    }
    internal void Choose(string? path)
    {
        file=null;Preview.Source=null;Hint.Visibility=Visibility.Visible;
        FileLabel.Text="支持 JPG、PNG、BMP、TIFF 和 WebP";FileLabel.ToolTip=null;
        GenerateButton.IsEnabled=false;PickButton.Content="选择样图";
        if(path==null)return;
        try
        {
            using var image=Geometry.Load(path);
            Preview.Source=DeskWindow.Photo(Geometry.Jpg(image),Math.Min(1200,image.Width));
            file=path;FileLabel.Text=Path.GetFileName(path);FileLabel.ToolTip=path;
            Hint.Visibility=Visibility.Collapsed;GenerateButton.IsEnabled=true;PickButton.Content="更换样图";
        }
        catch(Exception ex){desk.Warn(ex.Message);}
    }
    async void CreateClick(object sender,RoutedEventArgs e)=>await Generate();
    internal async Task Generate()
    {
        if(file is not {} path||desk.PageHost.Content!=this)return;
        double w,h;
        try{w=Ui.Number(LabelWidth.Text,"宽度",10,106);h=Ui.Number(LabelHeight.Text,"高度",8,300);}
        catch(Exception ex){desk.Warn(ex.Message);return;}
        Scan? scan=null;
        if(!await desk.Busy("读取制模样图","定位纸边、校正透视并识别条码和文字…",async token=>{
            scan=await Task.Run(()=>desk.Analyzer.Read(path,[],width:w,height:h,token:token),token);
        },true)||scan==null)return;
        if(CheckEdges.IsChecked==true||!scan.BorderFound)
        {
            CornerDialog dialog;
            try
            {
                dialog=new CornerDialog(scan,"核对制模范围，确认后生成草稿"){Owner=desk};
                if(dialog.ShowDialog()!=true)return;
            }
            catch(Exception ex){desk.Warn(ex.Message);return;}
            if(!await desk.Busy("校正样图","按指定的四角重新识别…",async token=>{
                scan=await Task.Run(()=>desk.Analyzer.Read(path,[],null,w,h,dialog.Points,dialog.Turns,token),token);
            },true))return;
        }
        Layout? draft=null;
        if(await desk.Busy("制作新模板","测量字体、条码和图标的位置…",async token=>{
            draft=await Task.Run(()=>Designer.Draft(scan,[],false),token);
        })&&draft!=null)desk.ShowEditor(draft,scan,true);
    }
}
