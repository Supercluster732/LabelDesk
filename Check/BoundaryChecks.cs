using LabelDesk.Vision;
using OpenCvSharp;

// The optional local photo is not distributed. Reference points are the
// intersections of the straight sides, extrapolated across the rounded tips.
internal static class BoundaryChecks
{
    public static int Run(string file)
    {
        using var photo=Geometry.Load(file);
        Point2f[] expected=[new(140,742),new(1133,751),new(1100,1385),new(152,1371)];
        if(photo.Size()!=new Size(1280,1706))throw new ArgumentException("Supply the original 1280 × 1706 single-column barcode photo");
        using var reader=new Analyzer();
        var scan=reader.Read(file,[],width:75,height:50);
        Point2f[] points=Geometry.Points(scan.Corners,photo);
        double[] errors=points.Zip(expected,(a,b)=>a.DistanceTo(b)).ToArray();
        Console.WriteLine($"Detected={scan.BorderFound} Turns={scan.Turns} Corners="+string.Join(" ",points.Select(p=>$"({p.X:F1},{p.Y:F1})"))+
            " Errors (px)="+string.Join(", ",errors.Select(e=>e.ToString("F1"))));
        using var gray=photo.CvtColor(ColorConversionCodes.BGR2GRAY);
        Point[] contour=points.Select(p=>new Point(Math.Round(p.X),Math.Round(p.Y))).ToArray();
        var color=errors.Max()<12?new Scalar(101,144,0):new Scalar(35,55,220);
        Cv2.Polylines(photo,[contour],true,color,2,LineTypes.AntiAlias);
        foreach(var p in contour)Cv2.Circle(photo,p,8,color,3,LineTypes.AntiAlias);
        using var detail=new Mat(photo,new Rect(32,652,1236,838));
        detail.SaveImage(".work/verify/boundary.png");
        string[] required=["ean","imei1","imei2","sn","model","name","color","capacity"];
        var missing=required.Where(key=>string.IsNullOrWhiteSpace(scan.Values.GetValueOrDefault(key))).ToArray();
        Console.WriteLine($"Codes={scan.Codes.Count} Missing={string.Join(",",missing)}");
        bool ok=scan.BorderFound&&scan.Turns==0&&errors.Max()<12&&scan.Codes.Count==4&&missing.Length==0;
        foreach(var (scale,degrees) in new[]{(.75,0),(.6,0),(.88,3),(.92,-3)})
        {
            var center=new Point2f(photo.Width/2f,photo.Height/2f);
            using var transform=Cv2.GetRotationMatrix2D(center,degrees,scale);
            using var variant=new Mat();
            Cv2.WarpAffine(gray,variant,transform,gray.Size(),InterpolationFlags.Linear,BorderTypes.Replicate);
            var raw=Codecs.Locate(variant);
            var measured=Geometry.Find(variant,raw,1.5,out var found,75);
            Point2f Project(Point2f p)=>new(
                (float)(p.X*transform.At<double>(0,0)+p.Y*transform.At<double>(0,1)+transform.At<double>(0,2)),
                (float)(p.X*transform.At<double>(1,0)+p.Y*transform.At<double>(1,1)+transform.At<double>(1,2)));
            var error=Geometry.Points(measured,variant).Zip(expected,(p,q)=>p.DistanceTo(Project(q))).Max()/scale;
            Console.WriteLine($"Scale={scale} Angle={degrees} Codes={raw.Count} Detected={found} Max equivalent error={error:F1}px");
            ok&=found&&error<13;
        }
        return ok?0:1;
    }
}
