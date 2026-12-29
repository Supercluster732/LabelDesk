using OpenCvSharp;
using SkiaSharp;
using LabelDesk.Printing;
namespace LabelDesk.Vision;

public static class Masks
{
    // A mark with open arrows or disconnected strokes has several contours.
    // Find the entire known silhouette before tracing individual unknown shapes.
    internal static IEnumerable<Element> LocateSymbols(Mat binary,Mat photo,double width,double height)
    {
        foreach(var (vector,name,w,h) in new[]{("ccc","CCC",10.5,7.98),("efup20","环保使用期限 20",9.08,8.32)})
        {
            using var png=Cv2.ImDecode(Symbols.Png(vector,320,(int)Math.Round(h/w*320)),ImreadModes.Unchanged);
            using var alpha=new Mat();
            Cv2.ExtractChannel(png,alpha,3);
            double best=0;
            Rect found=default;
            foreach(double scale in new[]{1,.95,1.05,.90,1.10,.8,1.2,.70,1.35,1.5,.55})
            {
                int W=(int)Math.Round(binary.Width*w/width*scale),H=(int)Math.Round(binary.Height*h/height*scale);
                if(W<18||H<18||W>binary.Width||H>binary.Height)continue;
                using var model=alpha.Resize(new Size(W,H),0,0,InterpolationFlags.Area);
                using var scores=new Mat();
                Cv2.MatchTemplate(binary,model,scores,TemplateMatchModes.CCoeffNormed);
                Cv2.MinMaxLoc(scores,out _,out double value,out _,out Point point);
                if(value>best){best=value;found=new Rect(point.X,point.Y,W,H);}
                if(best>.93)break;
            }
            // The same symbol is often printed with independent X/Y scales.
            // Refine on the local silhouette so a connected scratch or
            // annotation cannot enlarge the captured icon.
            if(best is >.35 and <.92)
            {
                var area0=Geometry.Clip(new Rect(found.X-found.Width/2,found.Y-found.Height/2,found.Width*2,found.Height*2),binary);
                using var local=new Mat(binary,area0);
                var start=found;
                using var scores=new Mat();
                for(int i=-3;i<=3;i++)
                for(int j=-3;j<=3;j++)
                {
                    int W=(int)Math.Round(start.Width*(1+.035*i)),H=(int)Math.Round(start.Height*(1+.035*j));
                    if(W>local.Width||H>local.Height)continue;
                    using var model=alpha.Resize(new Size(W,H),0,0,InterpolationFlags.Area);
                    Cv2.MatchTemplate(local,model,scores,TemplateMatchModes.CCoeffNormed);
                    Cv2.MinMaxLoc(scores,out _,out double score,out _,out Point point);
                    if(score>best){best=score;found=new Rect(point.X+area0.X,point.Y+area0.Y,W,H);}
                }
            }
            if(best<.61)continue;
            double fw=found.Width*width/binary.Width,fh=found.Height*height/binary.Height;
            var area=Geometry.Clip(new Rect(found.X-2,found.Y-2,found.Width+4,found.Height+4),binary);
            yield return new Element{Kind=Kind.Image,Name=name,Vector=vector,NeedsReview=best<.81,
                X=Math.Round(found.X*width/binary.Width,3),Y=Math.Round(found.Y*height/binary.Height,3),W=fw,H=fh,
                Mask=Convert.ToBase64String(Symbols.Png(vector,Render.Px(fw)*2,Render.Px(fh)*2)),
                Fingerprint=Fingerprint(photo,area)};
        }
    }
    // Reconstruct a monochrome foreground with transparent holes from a photographed icon.
    public static string Extract(Mat src, Rect area)
    {
        using var patch=new Mat(src,area);
        using var gray=patch.CvtColor(ColorConversionCodes.BGR2GRAY);
        using var up=gray.Resize(new Size(),3,3,InterpolationFlags.Lanczos4);
        using Mat alpha=new();
        Cv2.GaussianBlur(up,up,new Size(3,3),.7);
        Cv2.Threshold(up,alpha,0,255,ThresholdTypes.BinaryInv|ThresholdTypes.Otsu);
        Cv2.FindContours(alpha,out Point[][] contours,out _,RetrievalModes.External,ContourApproximationModes.ApproxSimple);
        foreach(var c in contours.Where(c=>Cv2.ContourArea(c)<alpha.Total()*.0007))Cv2.DrawContours(alpha,[c],-1,Scalar.Black,-1);
        var bounds=Cv2.BoundingRect(alpha);
        if(bounds.Width<4||bounds.Height<4)throw new InvalidDataException("选区内没有足够清晰的图案");
        using var sub=new Mat(alpha,bounds);
        using Mat ink=new(sub.Size(),MatType.CV_8UC1,Scalar.Black);
        using Mat rgba=new();
        Cv2.Merge([ink,ink,ink,sub],rgba);
        return Convert.ToBase64String(rgba.ImEncode(".png"));
    }
    public static string FromFile(string path)
    {
        using var stream=File.OpenRead(path);
        using var codec=SKCodec.Create(stream);
        if(codec==null||codec.Info.Width>5000||codec.Info.Height>5000)throw new InvalidDataException("图片无效或超过 5000 像素");
        using var decoded=SKBitmap.Decode(codec)??throw new InvalidDataException("图标读取失败");
        int w=decoded.Width,h=decoded.Height;
        double scale=Math.Min(1,1200.0/Math.Max(w,h));
        using var bitmap=decoded.Resize(new SKImageInfo(Math.Max(1,(int)(w*scale)),Math.Max(1,(int)(h*scale))),new SKSamplingOptions(SKFilterMode.Linear));
        var pixels=bitmap.Pixels;
        for(int i=0;i<pixels.Length;i++)
        {
            var c=pixels[i];
            pixels[i]=c.Alpha>=110&&(c.Red*299+c.Green*587+c.Blue*114)<152000 ?SKColors.Black:SKColors.Transparent;
        }
        bitmap.Pixels=pixels;
        using var encoded=bitmap.Encode(SKEncodedImageFormat.Png,100);
        return Convert.ToBase64String(encoded.ToArray());
    }
    public static string Fingerprint(Mat src,Rect area)
    {
        if(area.Width<4||area.Height<4)return "";
        using var roi=new Mat(src,area);
        using var gray=roi.CvtColor(ColorConversionCodes.BGR2GRAY);
        using Mat binary=new();
        Cv2.Threshold(gray,binary,0,255,ThresholdTypes.BinaryInv|ThresholdTypes.Otsu);
        var bounds=Cv2.BoundingRect(binary);
        if(bounds.Width<2||bounds.Height<2)return "";
        using var trimmed=new Mat(binary,bounds);
        using var small=trimmed.Resize(new Size(24,10),0,0,InterpolationFlags.Area);
        small.GetArray(out byte[] a);
        return Convert.ToBase64String(a);
    }
    public static double Difference(string? a,string? b)
    {
        if(string.IsNullOrEmpty(a)||string.IsNullOrEmpty(b))return 1;
        var x=Convert.FromBase64String(a);var y=Convert.FromBase64String(b);
        if(x.Length!=y.Length)return 1;
        return x.Zip(y,(i,j)=>Math.Abs(i-j)).Average()/255;
    }
}
