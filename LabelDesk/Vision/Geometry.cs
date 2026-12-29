using OpenCvSharp;
namespace LabelDesk.Vision;

public static class Geometry
{
    public static Rect Clip(Rect r,Mat m)=>r & new Rect(0,0,m.Width,m.Height);
    public static Rect Pixels(Mark r,Mat m,double w,double h)=>Clip(new((int)Math.Floor(r.X*m.Width/w),(int)Math.Floor(r.Y*m.Height/h),
        (int)Math.Ceiling(r.W*m.Width/w),(int)Math.Ceiling(r.H*m.Height/h)),m);
    public static Mat Load(string path,int turns=0)
    {
        if(new FileInfo(path).Length>64L*1024*1024)throw new InvalidDataException("照片超过 64 MB，请先缩小");
        using var src=Cv2.ImDecode(File.ReadAllBytes(path),ImreadModes.Color);
        if(src.Empty()||src.Width<120||src.Height<80)throw new InvalidDataException("无法读取照片或照片分辨率过低");
        int side=Math.Max(src.Width,src.Height);
        Mat photo=side>2600?src.Resize(new(),2600d/side,2600d/side,InterpolationFlags.Area):src.Clone();
        Rotate(photo,turns);
        return photo;
    }
    public static void Rotate(Mat m,int n)
    {
        var t=(n%4+4)%4;if(t==0)return;
        Cv2.Rotate(m,m,t switch{1=>RotateFlags.Rotate90Clockwise,2=>RotateFlags.Rotate180,_=>RotateFlags.Rotate90Counterclockwise});
    }
    public static byte[] Jpg(Mat image,int quality=96)=>image.ImEncode(".jpg",new ImageEncodingParam(ImwriteFlags.JpegQuality,quality));
    public static double[] Full=>[0,0,1,0,1,1,0,1];
    public static Mat Rectify(Mat photo,double[] corners,double w,double h)
    {
        var pts=Points(corners,photo);
        if(!Cv2.IsContourConvex(pts.Select(p=>new Point(p.X,p.Y)).ToArray()) || Cv2.ContourArea(pts,true)<photo.Width*photo.Height*.004)
            throw new InvalidDataException("请按左上、右上、右下、左下顺序调整四角，避免交叉或范围过小。");
        double d=Math.Clamp((pts[0].DistanceTo(pts[1])+pts[2].DistanceTo(pts[3]))*.5/w,12,24);
        d=Math.Min(d,2100/Math.Max(w,h));
        int width=Math.Max(32,(int)Math.Round(w*d)),height=Math.Max(32,(int)Math.Round(h*d));
        Point2f[] dest=[new(0,0),new(width-1,0),new(width-1,height-1),new(0,height-1)];
        using var m=Cv2.GetPerspectiveTransform(pts,dest);
        Mat label=new();Cv2.WarpPerspective(photo,label,m,new(width,height),InterpolationFlags.Cubic,BorderTypes.Constant,Scalar.White);
        return label;
    }
    public static Point2f[] Points(double[] corners,Mat photo)=>Enumerable.Range(0,4)
        .Select(i=>new Point2f((float)(corners[i*2]*(photo.Width-1)),(float)(corners[i*2+1]*(photo.Height-1)))).ToArray();
    public static double[] Find(Mat gray,List<ReadCode> codes,double aspect,out bool detected,double width=0)
    {
        int w=gray.Width,h=gray.Height;
        using var smooth=gray.GaussianBlur(new Size(5,5),1.3);
        using Mat edges=new();
        using Mat k=Cv2.GetStructuringElement(MorphShapes.Rect,new Size(5,5));
        double best=double.MaxValue;Point[]? corners=null;
        foreach(int threshold in new[]{18,9,32,55,90})
        {
            Cv2.Canny(smooth,edges,threshold*.45,threshold);
            Cv2.MorphologyEx(edges,edges,MorphTypes.Close,k);
            Cv2.FindContours(edges,out Point[][] sets,out _,RetrievalModes.List,ContourApproximationModes.ApproxSimple);
            foreach(var c in sets)
            {
                double area=Cv2.ContourArea(c);
                if(area<w*h*.025||area>w*h*.999)continue;
                var quad=Cv2.ApproxPolyDP(c,.022*Cv2.ArcLength(c,true),true);
                if(quad.Length!=4||!Cv2.IsContourConvex(quad))continue;
                var pts=quad.OrderBy(p=>p.Y).ToArray();
                var order=pts.Take(2).OrderBy(p=>p.X).Concat(pts.Skip(2).OrderByDescending(p=>p.X)).ToArray();
                if(!Cv2.IsContourConvex(order))continue;
                double top=order[0].DistanceTo(order[1]),bottom=order[2].DistanceTo(order[3]),
                      left=order[0].DistanceTo(order[3]),right=order[1].DistanceTo(order[2]);
                double ratio=(top+bottom)/(left+right);
                double err=Math.Abs(Math.Log(ratio/aspect));
                if(err>.45||Math.Min(top/bottom,bottom/top)<.52||Math.Min(left/right,right/left)<.52)continue;
                var contained=codes.Where(b=>Cv2.PointPolygonTest(order,new Point2f((float)b.Region.CX,(float)b.Region.CY),false)>=0).ToList();
                if(codes.Count>0 && contained.Count==0)continue;
                var score=err*2.1+(codes.Count-contained.Count)*1.9+(codes.Count>0?.75:-.5)*area/(w*h);
                if(contained.Count>0)
                {
                    double mx=contained.Min(b=>b.Region.X),mt=contained.Min(b=>b.Region.Y);
                    score+=Math.Abs((mx-order[0].X)/top-.032)*1.4+Math.Abs((mt-order[0].Y)/left-.04)*1.2;
                }
                if(score<best){best=score;corners=Refit(c,order);}
            }
        }
        detected=corners!=null;
        if(StickerGeometry.Find(gray,codes,aspect) is {} sticker)
        {
            // A distinct inner seam can displace an outer box contour.
            // For nearly coincident edges, keep the precise closed contour.
            if(corners==null||Cv2.ContourArea(Points(sticker,gray))<.90*Cv2.ContourArea(corners))
            {
                detected=true;
                return sticker;
            }
        }
        if(corners!=null)
        {
            // A closed rectangle may be the outside of the box. Prefer an
            // inner seam only if it has independent edge and barcode support.
            if(codes.Count>=3)
            {
                double span=codes.Max(p=>p.Region.X+p.Region.W)-codes.Min(p=>p.Region.X);
                if(span<.79*corners[0].DistanceTo(corners[1]) &&
                   BarGeometry.Find(gray,codes,aspect,out bool inner,width) is {} inside&&inner)
                    return inside;
            }
            return corners.SelectMany(p=>new[]{Math.Clamp((double)p.X/(w-1),0,1),Math.Clamp((double)p.Y/(h-1),0,1)}).ToArray();
        }
        if(Math.Abs((double)w/h/aspect-1)<.015)return Full;
        return BarGeometry.Find(gray,codes,aspect,out detected,width)??Full;
    }
    private static Point[] Refit(Point[] contour,Point[] quad)
    {
        // Ignore the rounded corners, intersect least-squares lines fitted along the four straight edges.
        Line2D[] lines=new Line2D[4];
        for(int i=0;i<4;i++)
        {
            Point a=quad[i],b=quad[(i+1)%4];
            double dx=b.X-a.X,dy=b.Y-a.Y,len=a.DistanceTo(b);
            var segment=contour.Where(p=>{
                double x=p.X-a.X,y=p.Y-a.Y,t=(x*dx+y*dy)/(len*len);
                return t>.08&&t<.92&&Math.Abs(x*dy-y*dx)/len<Math.Max(len*.032,12);
            }).ToArray();
            if(segment.Length<4)return quad;
            lines[i]=Cv2.FitLine(segment,DistanceTypes.Huber,0,.01,.01);
        }
        Point[] result=new Point[4];
        for(int i=0;i<4;i++)
        {
            var a=lines[(i+3)%4];var b=lines[i]; double det=a.Vx*b.Vy-a.Vy*b.Vx;
            if(Math.Abs(det)<.4)return quad;
            double t=((b.X1-a.X1)*b.Vy-(b.Y1-a.Y1)*b.Vx)/det;
            result[i]=new Point(Math.Round(a.X1+t*a.Vx),Math.Round(a.Y1+t*a.Vy));
            if(result[i].DistanceTo(quad[i])>Math.Max(20,quad[i].DistanceTo(quad[(i+1)%4])*.09))return quad;
        }
        return result;
    }
}
