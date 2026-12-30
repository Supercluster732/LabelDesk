using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LabelDesk;
using LabelDesk.UI;
using LabelDesk.Printing;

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
        var m=root.Margin;
        var bitmap=new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth+m.Left+m.Right),
            (int)Math.Ceiling(root.ActualHeight+m.Top+m.Bottom),96,96,PixelFormats.Pbgra32);
        bitmap.Render(w);
        PngBitmapEncoder enc=new();enc.Frames.Add(BitmapFrame.Create(bitmap));
        using var file=File.Create(".work/verify/"+name+".png");enc.Save(file);
        Console.WriteLine(name+" "+root.RenderSize);
    }
    static void Click(Button button)=>button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
    static async Task WaitForRecognition(DeskWindow w)
    {
        var timeout=System.Diagnostics.Stopwatch.StartNew();
        while(w.BusyPanel.Visibility==Visibility.Visible&&timeout.Elapsed.TotalSeconds<90)await Task.Delay(60);
        if(w.BusyPanel.Visibility==Visibility.Visible)throw new TimeoutException("Recognition");
        await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
    }
    static void AcceptCorners(CornerDialog dialog,string name)
    {
        try
        {
            Snap(dialog,name);
            var root=(DockPanel)dialog.Content;
            var buttons=root.Children.OfType<StackPanel>().Single();
            Click(buttons.Children.OfType<Button>().Last());
        }
        finally{if(dialog.IsVisible)dialog.Close();}
    }
    static async Task ApplyCornerDialog(DeskWindow w,double[] points,string name)
    {
        var pending=w.Dispatcher.InvokeAsync(()=>
        {
            var dialog=w.OwnedWindows.OfType<CornerDialog>().Single();
            Array.Copy(points,dialog.Points,8);
            AcceptCorners(dialog,name);
        },DispatcherPriority.ApplicationIdle);
        Click(w.Work.CropButton);
        await pending;
        await WaitForRecognition(w);
    }
    public static int Manage()
    {
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        Program.Theme(app);
        string dir=Path.GetFullPath(Path.Combine(".work/verify","manage-"+Guid.NewGuid().ToString("N")));
        var w=new DeskWindow(dir){ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.Manual,
            ShowActivated=false,Left=-5000,Top=-4000,Width=1040,Height=700,WindowState=WindowState.Normal};
        w.Show();
        try
        {
            var lib=w.Library;
            var original=w.Default;
            var a=original.Copy();a.Title="测试模板 A";a=lib.Save(a,true);a=lib.Save(a,false);
            var b=a.Copy();b.Title="测试模板 B";b=lib.Save(b,true);
            var row=new Scan{MatchedId=a.Id,MatchedRevision=a.Revision};
            w.Rows.Add(row);w.ShowWork();w.Work.Use(a);
            w.ShowShelf();
            var shelf=w.Shelf;
            shelf.Search.Text="测试模板";
            Click(shelf.SelectResults);
            Check(shelf.Selection.Count==2,"select search results");
            Snap(w,"library-multiple");
            static IEnumerable<T> Children<T>(DependencyObject parent) where T:DependencyObject
            {
                for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
                {
                    var child=VisualTreeHelper.GetChild(parent,i);
                    if(child is T match)yield return match;
                    foreach(var other in Children<T>(child))yield return other;
                }
            }
            var first=Children<CheckBox>(shelf).First();
            void ToggleSelection(bool on)
            {
                first.IsChecked=on;
                first.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            }
            ToggleSelection(false);
            Check(shelf.Selection.Count==1,"unchecking one template leaves the other selected");
            ToggleSelection(true);
            Check(shelf.Selection.Count==2,"individual checkbox reselects a template");
            Check(shelf.ExportTo(dir)==2&&shelf.ExportTo(dir)==2&&Directory.GetFiles(dir,"*.tlabel").Length==4,"batch exports never overwrite");
            shelf.Search.Text="测试模板 B";
            Check(shelf.Selection.Count==2,"filter preserves selection");
            shelf.ChangeAvailability();
            Check(lib.Templates.Single()==original&&lib.Removed.Count==2,"hide only selected IDs");
            w.ShowWork();
            Check(w.Work.Active.Id==a.Id&&w.Work.TemplatePicker.SelectedItem==a&&
                !w.Work.ImportPicker.Items.Contains(a)&&w.Work.ImportPicker.SelectedIndex==0,"existing queue keeps binding, new imports exclude removed");
            w.ShowShelf();Click(shelf.Trash);
            Check(shelf.Selection.Count==0,"group change clears selection");
            Snap(w,"library-removed");
            Click(shelf.SelectResults);shelf.ChangeAvailability();
            Check(lib.Removed.Count==0&&lib.Templates.Count==3,"restore filtered set");
            Click(shelf.Available);Click(shelf.SelectResults);
            shelf.ChangeAvailability();
            var reopened=new DeskWindow(dir){ShowInTaskbar=false,ShowActivated=false};
            Check(reopened.Library.Templates.Count==0&&reopened.Library.Removed.Count==3,"all removed including built-in survives restart");
            reopened.ShowShelf();Click(reopened.Shelf.Trash);Click(reopened.Shelf.SelectResults);
            reopened.Shelf.ChangeAvailability();
            var restored=new Library(dir);
            Check(restored.Templates.Count==3&&restored.Find(a.Id)?.Revision==2&&restored.Revisions(a).Count==2,
                "restore keeps IDs, revisions and built-in");
            reopened.Close();
            var draft=original.Copy();
            draft.Approved=false;
            var code=draft.Elements.First(p=>p.Kind==Kind.Ean13);
            var text=draft.Elements.First(p=>p.Kind==Kind.Text&&!p.Keys().Any());
            foreach(var part in draft.Elements)part.NeedsReview=part==code||part==text;
            var sample=new Scan{Width=draft.Width,Height=draft.Height,Values=draft.Sample(),Aligned=Render.Make(draft,draft.Sample()).Png()};
            w.ShowEditor(draft,sample,true);
            var editor=w.Editor;
            editor.Select.SelectedItem=editor.Board.Layout!.Elements.Single(p=>p.Kind==Kind.Ean13);
            w.UpdateLayout();Snap(w,"guided-ean");
            Check(!editor.Advanced.IsExpanded&&editor.ReferenceImage.Source!=null&&editor.ConfirmPart.IsVisible
                &&editor.Instruction.Text.Contains("13"),"guided EAN panel with original crop");
            var number=Children<TextBox>(editor.Basics).Single();
            void EnterNumber(string value)
            {
                number.Text=value;
                number.RaiseEvent(new System.Windows.Input.KeyboardFocusChangedEventArgs(
                    System.Windows.Input.Keyboard.PrimaryDevice,0,number,editor.ConfirmPart)
                    {RoutedEvent=System.Windows.Input.Keyboard.LostKeyboardFocusEvent});
            }
            EnterNumber("2000000000007");
            Check(!editor.ConfirmPart.IsEnabled&&editor.NextStep.Text.Contains("校验")&&editor.Board.Selected!.NeedsReview,
                "invalid EAN check digit leaves the item pending with a correction hint");
            EnterNumber("2000000000008");
            Check(editor.ConfirmPart.IsEnabled&&editor.ExportValues()["ean"]=="2000000000008",
                "correcting the EAN enables confirmation again");
            Click(editor.Review);
            Check(editor.Board.Selected?.Kind==Kind.Text&&editor.Board.Layout.Elements.Count(p=>p.NeedsReview)==2,
                "skip keeps both items pending");
            Click(editor.Review);
            Click(editor.ConfirmPart);
            Check(editor.Board.Selected?.Kind==Kind.Text&&editor.Board.Layout.Elements.Count(p=>p.NeedsReview)==1,
                "confirmation moves to the next pending item");
            Snap(w,"guided-fixed");
            Click(editor.ConfirmPart);
            Check(!editor.Board.Layout.Elements.Any(p=>p.NeedsReview)&&!editor.ConfirmPart.IsVisible,"completion hides review action");
            Click(editor.UndoButton);
            Check(editor.Board.Layout.Elements.Count(p=>p.NeedsReview)==1,"review is undoable");
            editor.Open(original,null,false);
            Check(editor.ReferenceImage.Source==null,"no stale reference photo");
            return 0;
        }
        finally{w.Editor.Open(w.Default,null,false);w.Rows.Clear();w.Close();app.Shutdown();}
    }
    public static int Run(string path,string? newPhoto)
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
                Check(w.Work.Current==null&&!w.Work.PngButton.IsEnabled,"empty queue cannot export placeholder numbers");
                Check(w.Title.Contains("V2.0")&&w.Work.BtwButton.Visibility==Visibility.Collapsed,"V2 PNG workflow");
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
                if(newPhoto!=null)
                {
                    await w.Work.LoadPhotos([newPhoto]);
                    await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
                    Snap(w,"new-label");
                    Check(w.PageHost.Content==w.Work && w.Work.Current!.MatchedId==null && !w.Work.PngButton.IsEnabled,"unknown photo stays in the queue until a template is chosen");
                    var first=w.Rows[0];
                    var unknown=w.Work.Current!;
                    var points=unknown.Corners.ToArray();points[0]+=.002;
                    await ApplyCornerDialog(w,points,"corners-unknown");
                    Check(w.PageHost.Content==w.Work&&w.Work.Current!.MatchedId==null&&w.Work.Current.Corners.SequenceEqual(points),
                        "manual crop of unmatched record stays unbound");
                    var original=w.Default;
                    w.Work.TemplatePicker.SelectedItem=original;
                    await WaitForRecognition(w);
                    Check(w.Work.Current!.MatchedId==original.Id&&w.Work.Current.Corners.SequenceEqual(points)&&!w.Work.Current.Ready,
                        "binding a different layout preserves manual corners and flags mismatch");
                    Snap(w,"mismatch");
                    await w.Work.Reprocess(file:path);
                    Check(w.Work.Current!.MatchedId==original.Id&&!w.Work.Current.Corners.SequenceEqual(points),"replacement keeps layout but resets crop");
                    Click(w.Work.RemoveButton);
                    Check(w.Work.Current==first&&first.Ready,"previous row unchanged");
                    points=first.Corners.ToArray();points[0]+=.0004;
                    await ApplyCornerDialog(w,points,"corners-bound");
                    var adjusted=w.Work.Current!;
                    Click(w.Work.RedoButton);
                    await WaitForRecognition(w);
                    Check(adjusted!=first&&w.Work.Current!=adjusted,"corner and reread buttons actually recognized twice");
                    var saved=w.Work.Current!;
                    Check(saved.MatchedId==original.Id&&saved.MatchedRevision==original.Revision&&saved.Corners.SequenceEqual(points)&&
                        saved.Turns==first.Turns&&saved.Ready&&w.PageHost.Content==w.Work&&w.Work.PngButton.IsEnabled,"manual crop and reread retain binding, version and PNG");
                    PngOutput.Write(w.Work.Active,saved.Values,".work/verify/work-corrected.png");
                    w.Work.Use(original);
                    await w.Work.LoadPhotos([newPhoto,path]);
                    Check(w.Rows.Count==3&&w.Rows.All(s=>s.MatchedId==original.Id)&&!w.Work.Current!.Ready&&w.PageHost.Content==w.Work,
                        "explicit preselection is used for the entire batch, including a mismatch");
                    Click(w.Work.RemoveButton);Click(w.Work.RemoveButton);
                    int templates=w.Library.Templates.Count;
                    Click(w.NavEdit);
                    Check(w.PageHost.Content==w.Maker&&w.Maker.Preview.Source==null&&!w.Maker.GenerateButton.IsEnabled,"new template asks for an independent sample");
                    w.Width=1040;w.Height=700;
                    await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
                    Snap(w,"create");
                    w.Width=1320;w.Height=850;
                    w.Maker.Choose(newPhoto);Snap(w,"selected-photo");
                    var accept=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(100)};
                    bool inspected=false;
                    accept.Tick+=(_,_)=>{
                        if(w.OwnedWindows.OfType<CornerDialog>().FirstOrDefault() is {} dialog)
                        {
                            inspected=true;accept.Stop();
                            AcceptCorners(dialog,"corners-make");
                        }
                    };
                    w.Maker.CheckEdges.IsChecked=true;
                    accept.Start();
                    try{await w.Maker.Generate();}finally{accept.Stop();}
                    Check(inspected,"manual check before creating an independent draft");
                    await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
                    Snap(w,"new-label-draft");
                    Check(w.PageHost.Content==w.Editor&&w.Editor.ExportPngButton.IsVisible&&w.Rows.Count==1&&w.Work.Current==saved&&
                        w.Library.Templates.Count==templates,"only explicit creation opens a draft; queue and library unchanged");
                    var layout=w.Editor.Board.Layout!;
                    var values=w.Editor.ExportValues();
                    Check(unknown.Values.Where(p=>p.Key is "imei1" or "imei2" or "sn" or "ean").All(p=>values.GetValueOrDefault(p.Key)==p.Value),
                        "draft PNG uses the source photo's codes");
                    PngOutput.Write(layout,values,".work/verify/editor-output.png");
                    var pixels=Render.Make(layout,values);
                    Check(pixels.Errors.Count==0&&pixels.Width==1772&&pixels.Height==1181,"editor PNG size and round trip");
                    Click(w.Editor.SelectTemplate);
                    await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
                    Snap(w,"draft-fields");
                    var check=w.Editor.TemplatePane.Children.OfType<CheckBox>().Single();
                    bool previous=layout.DarkBackground;
                    check.IsChecked=!previous;
                    check.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    Check(layout.DarkBackground!=previous,"switch background");
                    Click(w.Editor.UndoButton);
                    Check(w.Editor.Board.Layout!.DarkBackground==previous,"undo background");
                    w.Width=1040;w.Height=700;
                    await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
                    Snap(w,"draft-small");
                    w.Editor.Open(original,saved,false);
                    var originalElement=w.Editor.Board.Layout!.Elements.First();
                    originalElement.X+=.02;
                    await w.Editor.CorrectReference(points,first.Turns);
                    Check(w.Editor.Board.Layout.Id==original.Id&&w.Editor.Board.Layout.Revision==original.Revision&&
                        w.Editor.Board.Layout.Elements.First()==originalElement&&w.Work.Current==saved,"editor correction preserves layout and user edits");
                    w.ShowWork();
                    Check(w.Work.Current==saved&&w.Work.Current.Ready,"return from design keeps the queue");
                    Click(w.NavEdit);
                    w.Maker.Choose(path);
                    w.Maker.CheckEdges.IsChecked=false;
                    Click(w.Maker.GenerateButton);
                    await WaitForRecognition(w);
                    Check(w.PageHost.Content==w.Editor&&w.Editor.Board.Layout!.Id!=original.Id&&w.Work.Current==saved&&
                        w.Library.Templates.Count==templates,"even a known sample creates an independent draft in creation mode");
                    w.Editor.Open(original,null,false);
                }
                w.Rows.Clear();w.Close();app.Shutdown(0);
            }
            catch(Exception ex)
            {
                Console.Error.WriteLine(ex);
                w.Rows.Clear();
                if(w.Editor.Board.Layout is {} layout)w.Editor.Open(layout,null,false);
                app.Shutdown(2);
            }
        },DispatcherPriority.ApplicationIdle);
        return app.Run(w);
    }
}

