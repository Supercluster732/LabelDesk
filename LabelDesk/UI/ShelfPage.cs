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
    readonly TextBox search=new(){Width=230};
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
        var filters=Ui.Row(Ui.Text("搜索"),search,Ui.Text("按名称、型号或商品码筛选","MutedText"));
        filters.Margin=new(2,0,0,12);panel.Dock(filters,Dock.Top);
        search.TextChanged+=(_,_)=>Refresh();
        panel.Children.Add(new ScrollViewer{Content=stack,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        section.Child=panel;root.Children.Add(section);Content=root;
    }
    internal void Refresh()
    {
        stack.Children.Clear();
        foreach(var t in desk.Library.Templates)
        {
            if(!(t.Title+" "+string.Join(" ",t.Match.Values)).Contains(search.Text.Trim(),StringComparison.CurrentCultureIgnoreCase))continue;
            var dock=new DockPanel();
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
            var info=Ui.Text($"v{t.Revision}    ·    {t.Size}    ·    {t.Elements.Count} 个对象    ·    {(t.Approved?"已审核，可套用":"草稿，编辑并审核后可套用")}","MutedText");
            info.Margin=new(0,6,0,8);
            right.Children.Add(title);right.Children.Add(info);
            right.Children.Add(Ui.Text(string.Join("   /   ",t.Match.Where(p=>p.Key is "model" or "color" or "capacity" or "ean").Select(p=>p.Value)),"MutedText"));
            var actions=new WrapPanel{Margin=new(0,10,0,0)};
            void Add(string label,RoutedEventHandler action,bool allowed=true,string style="Small")
            {
                var b=Ui.Button(label,action,style);b.Margin=new(0,2,7,2);b.IsEnabled=allowed;actions.Children.Add(b);
            }
            Add("用于新导入",(_,_)=>{desk.ShowWork();desk.Work.Use(t);},t.Approved,"Primary");
            if(desk.Work.Current!=null)Add("套用到当前照片",async (_,_)=>{desk.ShowWork();await desk.Work.Reprocess(template:t);},t.Approved);
            Add("编辑",(_,_)=>desk.ShowEditor(t));
            Add("导出模板包",(_,_)=>desk.ExportPackage(t));
            Add("示例 PNG",(_,_)=>desk.ExportPng(t,t.Sample(),"_TEST"));
            Add("历史版本",(sender,_)=>History((Button)sender,t),true,"Flat");
            right.Children.Add(actions);dock.Children.Add(right);
            var border=new Border{Margin=new(0,0,8,12),Padding=new(15),Child=dock}.Use("Card");
            stack.Children.Add(border);
        }
        if(stack.Children.Count==0)stack.Children.Add(Ui.Text("没有匹配的模板","MutedText"));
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
            search.Text="";Refresh();desk.Tell("已导入  ·  "+t.Display);
        }catch(Exception ex){desk.Warn(ex.Message);}
    }
}
