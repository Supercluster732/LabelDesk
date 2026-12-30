using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LabelDesk.Printing;
using Microsoft.Win32;
namespace LabelDesk.UI;

public sealed class ShelfPage:UserControl
{
    readonly DeskWindow desk;
    readonly StackPanel stack=new();
    internal readonly TextBox Search=new(){Width=215,ToolTip="按名称、型号或商品码搜索"};
    internal readonly Button Available,Trash,SelectResults;
    readonly Button clear,change,export;
    readonly TextBlock status=Ui.Text("","MutedText");
    readonly Dictionary<string,(CheckBox check,Border card)> visible=[];
    readonly HashSet<string> selected=[];
    internal IReadOnlySet<string> Selection=>selected;
    bool removed;
    IEnumerable<Layout> Group=>removed?desk.Library.Removed:desk.Library.Templates;
    public ShelfPage(DeskWindow owner)
    {
        desk=owner;
        DockPanel root=new(){Margin=new(22,0,22,16)};
        var bar=new DockPanel{Height=76};
        var heading=Ui.Text("模板库","H");heading.FontSize=23;
        bar.Dock(Ui.Row(Ui.Button("导入模板包",(_,_)=>Pick()),Ui.Button("制作新模板",(_,_)=>desk.ShowNew(),"Primary")),Dock.Right);
        bar.Children.Add(heading);root.Dock(bar,Dock.Top);
        var section=new Border{Padding=new(17,13,17,16)}.Use("Card");
        var panel=new DockPanel();
        Available=Ui.Button("可用模板",(_,_)=>Switch(false),"Small");
        Trash=Ui.Button("已移除",(_,_)=>Switch(true),"Small");
        var filters=Ui.Row(Available,Trash,Ui.Text("   搜索"),Search,Ui.Text("名称、型号或商品码","MutedText"));
        filters.Margin=new(2,0,0,10);panel.Dock(filters,Dock.Top);
        SelectResults=Ui.Button("全选搜索结果",(_,_)=>{selected.UnionWith(visible.Keys);UpdateSelection();},"Small");
        clear=Ui.Button("清空选择",(_,_)=>{selected.Clear();UpdateSelection();},"Flat");
        change=Ui.Button("移除所选",(_,_)=>RequestChange(),"Small");
        export=Ui.Button("导出所选",(_,_)=>ExportSelected(),"Small");
        var manage=new DockPanel{Margin=new(2,0,0,12)};
        manage.Dock(Ui.Row(export,change),Dock.Right);
        manage.Children.Add(Ui.Row(SelectResults,clear,status));panel.Dock(manage,Dock.Top);
        Search.TextChanged+=(_,_)=>Refresh();
        panel.Children.Add(new ScrollViewer{Content=stack,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        section.Child=panel;root.Children.Add(section);Content=root;
    }
    void Switch(bool showRemoved)
    {
        if(showRemoved==removed)return;
        removed=showRemoved;selected.Clear();
        if(Search.Text.Length>0)Search.Clear();else Refresh();
    }
    void UpdateSelection()
    {
        int shown=0;
        foreach(var (id,(check,card)) in visible)
        {
            bool on=selected.Contains(id);
            check.IsChecked=on;
            card.Background=on?(Brush)FindResource("Mint"):Brushes.White;
            if(on)shown++;
        }
        int hidden=selected.Count-shown;
        status.Text=$"已选 {selected.Count} 项"+(hidden>0?$"（含筛选外 {hidden} 项）":"");
        SelectResults.IsEnabled=shown<visible.Count;
        clear.IsEnabled=export.IsEnabled=change.IsEnabled=selected.Count>0;
    }
    void RequestChange()
    {
        int hidden=selected.Count(id=>!visible.ContainsKey(id));
        var count=$"{selected.Count} 个模板"+(hidden>0?$"（含筛选外 {hidden} 个）":"");
        if(!desk.Ask(removed?$"恢复所选 {count}？它们将重新出现在可用模板中。":
            $"将所选 {count} 移至「已移除」？新照片将不再匹配这些模板。现有队列和历史版本保留，可随时恢复。"))return;
        try{ChangeAvailability();}catch(Exception ex){desk.Warn(ex.Message);}
    }
    internal void ChangeAvailability()
    {
        int n=selected.Count;
        desk.Library.SetRemoved(selected,!removed);
        selected.Clear();Refresh();
        desk.Tell(removed?$"已恢复 {n} 个模板。":$"已移除 {n} 个模板，可在「已移除」中勾选恢复。");
    }
    void ExportSelected()
    {
        var dialog=new OpenFolderDialog{Title=$"导出所选 {selected.Count} 个模板包到文件夹"};
        if(dialog.ShowDialog(desk)!=true)return;
        try{desk.Tell($"已导出 {ExportTo(dialog.FolderName)} 个模板包到 "+dialog.FolderName);}
        catch(Exception ex){desk.Warn(ex.Message);}
    }
    internal int ExportTo(string folder)
    {
        int n=0;
        foreach(var t in Group.Where(t=>selected.Contains(t.Id)))
        {
            string name=DeskWindow.SafeName(t.Title)+"_v"+t.Revision;
            string temp=Path.Combine(folder,Guid.NewGuid().ToString("N")+".tmp");
            try
            {
                Library.Export(t,temp);
                string dest=Path.Combine(folder,name+".tlabel");
                for(int i=2;File.Exists(dest);i++)dest=Path.Combine(folder,$"{name} ({i}).tlabel");
                File.Move(temp,dest);n++;
            }
            finally{if(File.Exists(temp))File.Delete(temp);}
        }
        return n;
    }
    internal void Refresh()
    {
        Available.Content=$"可用模板  {desk.Library.Templates.Count}";
        Trash.Content=$"已移除  {desk.Library.Removed.Count}";
        Available.Background=removed?Brushes.White:(Brush)FindResource("Mint");
        Trash.Background=removed?(Brush)FindResource("Mint"):Brushes.White;
        change.Content=removed?"恢复所选":"移除所选";
        change.Foreground=removed?(Brush)FindResource("Accent"):Brushes.Firebrick;
        selected.IntersectWith(Group.Select(t=>t.Id));
        stack.Children.Clear();visible.Clear();
        foreach(var t in Group)
        {
            if(!(t.Title+" "+string.Join(" ",t.Match.Values)).Contains(Search.Text.Trim(),StringComparison.CurrentCultureIgnoreCase))continue;
            var dock=new DockPanel();
            var check=new CheckBox{Content="",VerticalAlignment=VerticalAlignment.Center,ToolTip="选择 "+t.Title,Margin=new(0,0,10,0)};
            System.Windows.Automation.AutomationProperties.SetName(check,"选择 "+t.Title);
            check.Click+=(_,_)=>{
                if(check.IsChecked==true)selected.Add(t.Id);else selected.Remove(t.Id);
                UpdateSelection();
            };
            dock.Dock(check,Dock.Left);
            var picture=new Border{Background=new SolidColorBrush(Color.FromRgb(235,240,243)),Padding=new(13),CornerRadius=new(7),Margin=new(0,0,20,0)};
            try
            {
                using var raw=Render.Make(t,t.Sample(),false).Mat();
                using var small=raw.Resize(new OpenCvSharp.Size(480,Math.Max(1,(int)(480d*raw.Height/raw.Width))),0,0,OpenCvSharp.InterpolationFlags.Area);
                picture.Child=new Image{Width=191,Height=127,Source=DeskWindow.Photo(small.ImEncode(".png")),Stretch=Stretch.Uniform};
            }
            catch(Exception ex){picture.Child=Ui.Text(ex.Message);}
            dock.Dock(picture,Dock.Left);
            var right=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
            var title=Ui.Text(t.Title,"H");title.TextTrimming=TextTrimming.CharacterEllipsis;
            string state=removed?(t.Approved?"已移除，原为已审核模板":"已移除，原为草稿"):
                t.Approved?"已审核，可套用":"草稿，编辑并审核后可套用";
            var info=Ui.Text($"v{t.Revision}    ·    {t.Size}    ·    {t.Elements.Count} 个对象    ·    {state}","MutedText");
            info.Margin=new(0,6,0,8);
            right.Children.Add(title);right.Children.Add(info);
            right.Children.Add(Ui.Text(string.Join("   /   ",t.Match.Where(p=>p.Key is "model" or "color" or "capacity" or "ean").Select(p=>p.Value)),"MutedText"));
            var actions=new WrapPanel{Margin=new(0,10,0,0)};
            void Add(string label,RoutedEventHandler action,bool allowed=true,string style="Small")
            {
                var b=Ui.Button(label,action,style);b.Margin=new(0,2,7,2);b.IsEnabled=allowed;actions.Children.Add(b);
            }
            if(removed)actions.Children.Add(Ui.Text("勾选模板后点击「恢复所选」，原版本和审核状态都会保留。","MutedText"));
            else
            {
                Add("用于新导入",(_,_)=>{desk.ShowWork();desk.Work.Use(t);},t.Approved,"Primary");
                if(desk.Work.Current!=null)Add("套用到当前照片",async (_,_)=>{desk.ShowWork();await desk.Work.Reprocess(template:t);},t.Approved);
                Add("编辑",(_,_)=>desk.ShowEditor(t));
                Add("导出模板包",(_,_)=>desk.ExportPackage(t));
                Add("示例 PNG",(_,_)=>desk.ExportPng(t,t.Sample(),"_TEST"));
                Add("历史版本",(sender,_)=>History((Button)sender,t),true,"Flat");
            }
            right.Children.Add(actions);dock.Children.Add(right);
            var border=new Border{Margin=new(0,0,8,12),Padding=new(15),Child=dock}.Use("Card");
            visible[t.Id]=(check,border);stack.Children.Add(border);
        }
        if(stack.Children.Count==0)stack.Children.Add(Ui.Text(Search.Text.Length>0?"没有匹配的模板，请调整搜索条件。":
            removed?"还没有移除的模板。":"暂无可用模板。可在「已移除」中恢复，也可以导入或制作模板。","MutedText"));
        UpdateSelection();
    }
    void History(Button b,Layout t)
    {
        var choices=desk.Library.Revisions(t).ToList();
        var reference=Path.Combine(AppContext.BaseDirectory,"assets","Enjoy100.tlabel");
        if(Library.Read(reference).Id==t.Id)choices.Add(reference);
        var menu=new ContextMenu{PlacementTarget=b,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
        foreach(var path in choices)
        {
            try{
                var l=Library.Read(path);
                var item=new MenuItem{Header=l.Display+(l.Revision==t.Revision?"   · 当前":"")};
                item.Click+=(_,_)=>desk.ShowEditor(l);
                menu.Items.Add(item);
            }catch(Exception ex){desk.Tell(ex.Message);}
        }
        menu.IsOpen=true;
    }
    void Pick()
    {
        var dlg=new OpenFileDialog{Title="导入模板包",Filter="LabelDesk 模板包|*.tlabel",Multiselect=true};
        if(dlg.ShowDialog(desk)==true)foreach(var file in dlg.FileNames)Import(file);
    }
    public void Import(string path)
    {
        try{
            var t=Library.Read(path);
            var fonts=Render.FontVersions(t);
            bool same=fonts.All(p=>t.FontVersions.TryGetValue(p.Key,out var version)&&version==p.Value);
            if(!same)
            {
                if(!desk.Ask("本机字体版本与模板不一致。是否导入为草稿，核对排版后再保存？"))return;
                t.Approved=false;
            }
            if(t.Approved)
            {
                var errors=Render.Make(t,t.Sample()).Errors;
                if(errors.Count>0)throw new InvalidDataException(string.Join("；",errors));
            }
            if(desk.Library.Find(t.Id)!=null)
            {
                if(!desk.Ask("已存在相同模板编号，要将导入内容作为独立副本吗？"))return;
                t.Title+="（导入）";t=desk.Library.Save(t,true);
            }else t=desk.Library.Save(t,false);
            removed=false;selected.Clear();Search.Clear();Refresh();desk.Tell("已导入  ·  "+t.Display);
        }catch(Exception ex){desk.Warn(ex.Message);}
    }
}
