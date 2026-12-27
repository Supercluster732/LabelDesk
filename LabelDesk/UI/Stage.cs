using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LabelDesk.Printing;
using Rect=System.Windows.Rect;
using Point=System.Windows.Point;
namespace LabelDesk.UI;

public sealed class Stage : FrameworkElement
{
    public Layout? Layout {get;set;}
    public Element? Selected {get;set;}
    public bool Edit {get;set;}
    public double Overlay {get;set;}
    public bool PhotoOnly {get;set;}
    public bool Rulers {get;set;}=true;
    public bool ShowReview {get;set;}
    public BitmapSource? Image {get;set;}
    public BitmapSource? Photo {get;set;}
    public double Zoom {get;private set;}=1;
    public event Action<Element?>? Selection;
    public event Action? Changed,Changing,BeforeEdit,ZoomChanged;
    public event Action<Mark>? Captured;
    public bool RegionMode {get;set;}
    private Vector pan;
    private Rect bounds;
    private enum Drag { None,Move,Size,Pan,Region }
    private Drag drag;
    private Point start;
    private Mark? original;
    private Vector startPan;
    private Rect area;
    private static Brush ColorOf(string color)
    {
        var brush=(SolidColorBrush)new BrushConverter().ConvertFromString(color)!;brush.Freeze();return brush;
    }
    static readonly Brush Panel=ColorOf("#EDF2F5"),Guide=ColorOf("#8195A6"),Accent=ColorOf("#007F73"),Gold=ColorOf("#D17B1A"),Fill=ColorOf("#18008E80"),Shade=ColorOf("#130E2031");
    static readonly Pen Rule=new(ColorOf("#CCD7DE"),.85),SelectionPen=new(Accent,1.65),Paper=new(ColorOf("#C2CFD7"),.8),Review=new(Gold,1.2){DashStyle=DashStyles.Dash};
    static readonly Typeface Face=new("Segoe UI");
    static readonly DrawingBrush Dots;
    static Stage()
    {
        var drawing=new GeometryDrawing(ColorOf("#C9D5DB"),null,new EllipseGeometry(new(2,2),.8,.8));
        Dots=new DrawingBrush(drawing){Viewport=new Rect(0,0,16,16),Viewbox=new Rect(0,0,16,16),
            ViewportUnits=BrushMappingMode.Absolute,ViewboxUnits=BrushMappingMode.Absolute,TileMode=TileMode.Tile};
        Dots.Freeze();
    }
    public Stage(){Focusable=true;ClipToBounds=true; SnapsToDevicePixels=true;UseLayoutRounding=true;}
    public void Fit(){Zoom=1;pan=default;InvalidateVisual();ZoomChanged?.Invoke();}
    public void ZoomBy(double k,Point? at=null)
    {
        double old=Zoom;
        Zoom=Math.Clamp(Zoom*k,.55,9);
        var cursor=at??new Point(ActualWidth/2,ActualHeight/2);
        var offset=cursor-new Point(ActualWidth/2,ActualHeight/2);
        pan=offset-(offset-pan)*(Zoom/old);
        InvalidateVisual(); ZoomChanged?.Invoke();
    }
    public void FocusArea(Mark region)
    {
        if(Layout==null)return;
        double scale=FitScale();
        Zoom=Math.Clamp(Math.Min(ActualWidth/(region.W+6),ActualHeight/(region.H+8))/scale,1.25,6);
        pan=new Vector((Layout.Width*.5-region.CX)*scale*Zoom,(Layout.Height*.5-region.CY)*scale*Zoom);
        InvalidateVisual();ZoomChanged?.Invoke();
    }
    double FitScale()=>Layout==null?1:Math.Max(.2,Math.Min((ActualWidth-(Rulers?84:24))/Layout.Width,(ActualHeight-(Rulers?65:24))/Layout.Height));
    Rect Screen(Mark a)=>new(bounds.X+bounds.Width*a.X/Layout!.Width,bounds.Y+bounds.Height*a.Y/Layout.Height,
        a.W*bounds.Width/Layout.Width,a.H*bounds.Height/Layout.Height);
    Point Mm(Point p)=>new((p.X-bounds.Left)*Layout!.Width/bounds.Width,(p.Y-bounds.Top)*Layout.Height/bounds.Height);
    public string ZoomTitle()
    {
        if(Layout==null)return "";
        var pct=FitScale()*Zoom*VisualTreeHelper.GetDpi(this).DpiScaleX/Render.Scale*100;
        return $"{pct:0}%";
    }
    public void ActualSize(){if(Layout!=null)ZoomBy(Render.Scale/VisualTreeHelper.GetDpi(this).DpiScaleX/FitScale()/Zoom);}
    protected override void OnRender(DrawingContext dc)
    {
        double aw=ActualWidth,ah=ActualHeight;
        dc.DrawRectangle(Panel,null,new Rect(0,0,aw,ah));
        dc.DrawRectangle(Dots,null,new Rect(0,0,aw,ah));
        if(Layout==null||aw<35||ah<35)return;
        double scale=FitScale()*Zoom,w=Layout.Width*scale,h=Layout.Height*scale;
        pan.X=Math.Clamp(pan.X,-(aw+w)*.5+38,(aw+w)*.5-38);pan.Y=Math.Clamp(pan.Y,-(ah+h)*.5+38,(ah+h)*.5-38);
        double x=(aw-w)/2+pan.X+(Rulers?6:0),y=(ah-h)/2+pan.Y+(Rulers?6:0);
        bounds=new(x,y,w,h);
        dc.DrawRoundedRectangle(Shade,null,new(x+2,y+4,w,h),6,6);
        dc.DrawRoundedRectangle(Shade,null,new(x,y+1,w,h),6,6);
        dc.DrawRoundedRectangle(Brushes.White,Paper,bounds,5,5);
        dc.PushClip(new RectangleGeometry(bounds,5,5));
        if(Image!=null&&(!PhotoOnly||Photo==null))dc.DrawImage(Image,bounds);
        if(Photo!=null&&(PhotoOnly||Overlay>0))
        {
            dc.PushOpacity(PhotoOnly?1:Overlay);
            dc.DrawImage(Photo,bounds);dc.Pop();
        }
        dc.Pop();
        if(Rulers&&scale>=1)
        {
            double dpi=VisualTreeHelper.GetDpi(this).PixelsPerDip;
            void Number(int n,double u,double v)
            {
                FormattedText text=new(n.ToString(),CultureInfo.InvariantCulture,FlowDirection.LeftToRight,Face,10,Guide,dpi);
                dc.DrawText(text,new Point(u-text.Width/2,v-text.Height/2));
            }
            int step=scale<3?25:scale<6?10:5;
            for(int i=0;i<=Layout.Width;i++)
            {
                double pos=x+i*scale;
                if(pos<0||pos>aw)continue;
                if(i%step==0)Number(i,pos,y-15);
                if(i%step==0||scale>=5)dc.DrawLine(Rule,new(pos,y-1),new(pos,y-(i%step==0?8:4)));
            }
            for(int i=0;i<=Layout.Height;i++)
            {
                double pos=y+i*scale;
                if(pos<0||pos>ah)continue;
                if(i%step==0)Number(i,x-17,pos);
                if(i%step==0||scale>=5)dc.DrawLine(Rule,new(x-1,pos),new(x-(i%step==0?8:4),pos));
            }
        }
        if(Edit&&ShowReview)
            foreach(var item in Layout.Elements.Where(p=>p.NeedsReview))dc.DrawRectangle(null,Review,Screen(Mark.Of(item)));
        if(Edit&&Selected is { } e)
        {
            var r=Screen(Mark.Of(e));
            dc.DrawRectangle(Fill,SelectionPen,r);
            foreach(var pt in new[]{r.TopLeft,r.TopRight,r.BottomLeft,r.BottomRight})
                dc.DrawRectangle(pt==r.BottomRight&&!e.Locked?Accent:Brushes.White,SelectionPen,new(pt.X-3.5,pt.Y-3.5,7,7));
        }
        if(drag==Drag.Region)dc.DrawRectangle(Fill,SelectionPen,area);
    }
    protected override void OnMouseWheel(MouseWheelEventArgs e){ZoomBy(e.Delta>0?1.2:1/1.2,e.GetPosition(this));e.Handled=true;}
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        if(Layout==null||bounds.Width==0)return;
        Focus();start=e.GetPosition(this);startPan=pan;
        if(RegionMode&&bounds.Contains(start)){drag=Drag.Region;area=new(start,start);}
        else if(!Edit||e.MiddleButton==MouseButtonState.Pressed||Keyboard.IsKeyDown(Key.Space))drag=Drag.Pan;
        else
        {
            var pt=Mm(start);
            bool resize=Selected!=null && (Screen(Mark.Of(Selected)).BottomRight-start).Length<10;
            if(!resize)
            {
                Selected=Layout.Elements.LastOrDefault(p=>Screen(Mark.Of(p)).Contains(start));
                Selection?.Invoke(Selected);
            }
            if(Selected is {Locked:false} selected)
            {
                original=Mark.Of(selected);
                if(resize)original=original with {H=selected.H};
                drag=resize?Drag.Size:Drag.Move;
                BeforeEdit?.Invoke();
            }
            else drag=Drag.Pan;
        }
        CaptureMouse();InvalidateVisual();e.Handled=true;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        Point now=e.GetPosition(this);
        if(Layout==null)return;
        if(drag==Drag.None)
        {
            Cursor=RegionMode?Cursors.Cross:!Edit?Cursors.Hand:Selected!=null&&(Screen(Mark.Of(Selected)).BottomRight-now).Length<9?
                Cursors.SizeNWSE:Layout.Elements.Any(p=>Screen(Mark.Of(p)).Contains(now))?Cursors.SizeAll:Cursors.Arrow;
            return;
        }
        if(drag==Drag.Pan)pan=startPan+(now-start);
        if(drag==Drag.Region)area=Rect.Intersect(bounds,new(start,now));
        if((drag==Drag.Move||drag==Drag.Size)&&original!=null&&Selected is { } p)
        {
            var delta=Mm(now)-Mm(start);
            if(drag==Drag.Move)
            {
                p.X=Math.Round(Math.Clamp(original.X+delta.X,0,Math.Max(0,Layout.Width-p.W)),2);
                p.Y=Math.Round(Math.Clamp(original.Y+delta.Y,0,Math.Max(0,Layout.Height-p.TotalH)),2);
            }
            else
            {
                p.W=Math.Round(Math.Clamp(original.W+delta.X,.25,Math.Max(.25,Layout.Width-p.X)),2);
                p.H=Math.Round(Math.Clamp(original.H+delta.Y,.25,Math.Max(.25,Layout.Height-p.Y-(p.TotalH-p.H))),2);
            }
            Changing?.Invoke();
        }
        InvalidateVisual();
    }
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        var was=drag;drag=Drag.None;ReleaseMouseCapture();
        if(was is Drag.Move or Drag.Size)Changed?.Invoke();
        if(was==Drag.Region&&!area.IsEmpty&&area.Width>=3&&area.Height>=3)
        {
            var p=Mm(area.TopLeft);var q=Mm(area.BottomRight);
            RegionMode=false;Captured?.Invoke(new Mark(p.X,p.Y,q.X-p.X,q.Y-p.Y));
        }
        InvalidateVisual();
    }
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        if(drag is Drag.Move or Drag.Size){drag=Drag.None;Changed?.Invoke();}
        drag=Drag.None;
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if(!Edit||Layout==null||Selected is not { Locked:false } p)return;
        double inc=Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)?1:.1;
        if(e.Key is Key.Up or Key.Down or Key.Left or Key.Right)
        {
            BeforeEdit?.Invoke();
            p.X=Math.Round(Math.Clamp(p.X+inc*(e.Key==Key.Left?-1:e.Key==Key.Right?1:0),0,Math.Max(0,Layout.Width-p.W)),2);
            p.Y=Math.Round(Math.Clamp(p.Y+inc*(e.Key==Key.Up?-1:e.Key==Key.Down?1:0),0,Math.Max(0,Layout.Height-p.TotalH)),2);
            Changing?.Invoke();Changed?.Invoke();e.Handled=true;
        }
    }
}
