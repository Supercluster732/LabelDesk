using OpenCvSharp;

namespace LabelDesk.Vision;

// Some layouts put every barcode in the same column. In that case a box
// around the codes can omit most of the print. Look for connected ink first,
// then require four independently supported paper seams outside that ink.
internal static class StickerGeometry
{
    public static double[]? Find(Mat gray,List<ReadCode> codes,double aspect)
    {
        var bars=codes.Where(c=>c.Type!="QR"&&c.Region.H>=8).Select(c=>c.Region).ToArray();
        if(bars.Length<2)return null;
        int w=gray.Width,h=gray.Height;
        double span=bars.Max(b=>b.X+b.W)-bars.Min(b=>b.X);
        if(span<90||span>w*.77)return null;
        var sample=Geometry.Pixels(bars.MaxBy(b=>b.W)!,gray,w,h);
        if(sample.Width<8||sample.Height<4)return null;
        using var roi=new Mat(gray,sample);
        using var ink=new Mat();
        double threshold=Cv2.Threshold(roi,ink,0,255,ThresholdTypes.BinaryInv|ThresholdTypes.Otsu);
        Cv2.Threshold(gray,ink,threshold,255,ThresholdTypes.BinaryInv);
        foreach(double scale in new[]{.10,.16,.07})
        {
            int pad=Math.Max(3,(int)Math.Round(span*scale*.5));
            using var kernel=Cv2.GetStructuringElement(MorphShapes.Rect,new Size(2*pad+1,2*pad+1));
            using var joined=ink.Dilate(kernel);
            Cv2.FindContours(joined,out Point[][] contours,out _,RetrievalModes.List,ContourApproximationModes.ApproxSimple);
            foreach(var contour in contours)
            {
                var box=Cv2.BoundingRect(contour);
                if(box.Left==0||box.Top==0||box.Right>=w||box.Bottom>=h)continue;
                var print=new Rect(box.X+pad,box.Y+pad,box.Width-2*pad,box.Height-2*pad);
                if(print.Width<1.28*span||print.Height<60||Math.Abs(Math.Log(print.Width/(print.Height*aspect)))>.29)continue;
                if(bars.Any(b=>Cv2.PointPolygonTest(contour,new Point2f((float)b.CX,(float)b.CY),false)<0))continue;
                if(Fit(gray,print,aspect,threshold) is {} corners)return corners;
            }
        }
        return null;
    }

    readonly record struct Line(double Slope,double Offset)
    {
        public double At(double u)=>Slope*u+Offset;
    }
    static double[]? Fit(Mat gray,Rect print,double aspect,double threshold)
    {
        int w=gray.Width,h=gray.Height;
        gray.GetArray(out byte[] image);
        int radius=Math.Clamp((int)Math.Round(print.Width*.004),3,7);
        Line? Edge(bool horizontal,int start,int end,int origin,int direction)
        {
            int stride=horizontal?w:1,limit=horizontal?h:w;
            int length=end-start,step=Math.Max(1,length/160),mid=(start+end)/2;
            int a=start+length/18,b=end-length/18;
            // A paper seam can be either a highlight or a shadow. Reject
            // step edges at the outer box and cap the influence of lettering.
            int Ridge(int u,int v)
            {
                if(v<radius||v>=limit-radius)return 0;
                int i=horizontal?v*w+u:u*w+v;
                int l=image[i-stride*radius],r=image[i+stride*radius];
                if(Math.Abs(l-r)>22||Math.Min(l,r)<threshold)return 0;
                return image[i-stride]+2*image[i]+image[i+stride]-2*(l+r);
            }
            double best=0,k=0;
            int pos=0,polarity=0;
            for(int tilt=-20;tilt<=20;tilt++)
            {
                double slope=tilt*.006;
                for(int d=-(int)(print.Width*.016);d<=print.Width*.11;d++)
                {
                    int center=origin+direction*d,sum=0;
                    for(int u=a;u<b;u+=step)
                        sum+=Math.Clamp(Ridge(u,center+(int)Math.Round((u-mid)*slope)),-32,32);
                    double score=Math.Abs(sum)*step/(4.0*(b-a));
                    if(score>best){best=score;k=slope;pos=center;polarity=Math.Sign(sum);}
                }
            }
            if(best<1.45)return null;
            // Refine with local extrema on both halves. A slightly bowed
            // edge has stronger curvature at its ends than at its centre.
            List<Point> points=[];
            int reach=Math.Max(4,print.Width/90);
            for(int u=a;u<b;u+=step)
            {
                int center=pos+(int)Math.Round((u-mid)*k);
                double peak=6;int value=0;
                for(int v=center-reach;v<=center+reach;v++)
                {
                    double score=Math.Min(80,polarity*Ridge(u,v))-1.5*Math.Abs(v-center);
                    if(score>peak){value=v;peak=score;}
                }
                if(value>0)points.Add(new(u,value));
            }
            if(points.Count*step<.55*(b-a)||points[0].X>a+.2*length||points[^1].X<b-.2*length)return null;
            var fit=Cv2.FitLine(points,DistanceTypes.L2,0,.01,.01);
            if(Math.Abs(fit.Vx)<.98)return null;
            double slopeFit=fit.Vy/fit.Vx;
            return new(slopeFit,fit.Y1-slopeFit*fit.X1);
        }
        if(Edge(true,print.Left,print.Right,print.Top,-1) is not {} top||
           Edge(true,print.Left,print.Right,print.Bottom,1) is not {} bottom||
           Edge(false,print.Top,print.Bottom,print.Left,-1) is not {} left||
           Edge(false,print.Top,print.Bottom,print.Right,1) is not {} right)return null;
        static Point2f Intersect(Line x,Line y)
        {
            double u=x.At(y.Offset)/(1-x.Slope*y.Slope);
            return new((float)u,(float)y.At(u));
        }
        Point2f[] p=[Intersect(left,top),Intersect(right,top),Intersect(right,bottom),Intersect(left,bottom)];
        if(p.Any(q=>q.X<0||q.X>=w-1||q.Y<0||q.Y>=h-1))return null;
        double width=(p[0].DistanceTo(p[1])+p[2].DistanceTo(p[3]))*.5;
        double height=(p[0].DistanceTo(p[3])+p[1].DistanceTo(p[2]))*.5;
        if(width<print.Width*.96||height<print.Height*.96||Math.Abs(Math.Log(width/height/aspect))>.18)return null;
        return p.SelectMany(q=>new[]{(double)q.X/(w-1),(double)q.Y/(h-1)}).ToArray();
    }
}
