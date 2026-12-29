using OpenCvSharp;
using ZXing;
using ZXing.Common;
using System.Runtime.InteropServices;
namespace LabelDesk.Vision;

public static class Codecs
{
    // Return the exact module pattern. Render quantises each edge at print resolution.
    public static BitMatrix Encode(Kind kind,string text,bool compact=false)
    {
        Dictionary<EncodeHintType,object> settings=new(){{EncodeHintType.MARGIN,0}};
        if(kind==Kind.Code128&&!compact)settings[EncodeHintType.FORCE_CODE_SET]="B";
        if(kind==Kind.Qr)settings[EncodeHintType.CHARACTER_SET]="UTF-8";
        var type=kind switch {Kind.Ean13=>BarcodeFormat.EAN_13,Kind.Qr=>BarcodeFormat.QR_CODE,_=>BarcodeFormat.CODE_128};
        return new MultiFormatWriter().encode(text,type,1,1,settings);
    }
    private static BarcodeReaderGeneric Reader(bool qr)=>
        new()
        {
            AutoRotate=false, Options=new DecodingOptions
            {
                TryHarder=true, TryInverted=false,
                PossibleFormats=qr?[BarcodeFormat.QR_CODE]:[BarcodeFormat.CODE_128,BarcodeFormat.EAN_13,BarcodeFormat.UPC_A]
            }
        };

    public static Result? Decode(Mat gray,bool qr=false, bool tryScaled=true)
    {
        if(gray.Empty()||gray.Cols<8||gray.Rows<5) return null;
        var reader=Reader(qr);
        int w=gray.Width, h=gray.Height;
        using var part=gray.Clone();
        Result? Read(Mat mat)
        {
            byte[] b=new byte[mat.Rows*mat.Cols];
            Marshal.Copy(mat.Data,b,0,b.Length);
            return reader.Decode(b,mat.Cols,mat.Rows,RGBLuminanceSource.BitmapFormat.Gray8);
        }
        var found=Read(part);
        if(found!=null||!tryScaled||qr)return found;
        using var wide=part.Resize(new Size(Math.Min(2000,w*2),Math.Min(h,130)),0,0,InterpolationFlags.Cubic);
        found=Read(wide);
        if(found!=null)return found;
        using var blur=wide.GaussianBlur(new Size(0,0),1.6);
        Cv2.AddWeighted(wide,1.65,blur,-.65,0,wide);
        return Read(wide);
    }
    private static (string type,string text) From(Result result) => result.BarcodeFormat switch
    {
        BarcodeFormat.UPC_A=>("EAN13","0"+result.Text),
        BarcodeFormat.EAN_13=>("EAN13",result.Text),
        BarcodeFormat.QR_CODE=>("QR",result.Text),
        _=>("Code128",result.Text)
    };
    public static List<ReadCode> Locate(Mat gray)
    {
        // The gradient along the scan line is strongest over the bars.
        int unit=Math.Clamp((int)Math.Round(Math.Max(gray.Width,gray.Height)/1100d),1,4);
        using Mat gx=new(),gy=new(),grad=new(),binary=new();
        Cv2.Sobel(gray,gx,MatType.CV_16S,1,0);
        Cv2.Sobel(gray,gy,MatType.CV_16S,0,1);
        Cv2.ConvertScaleAbs(gx,gx);Cv2.ConvertScaleAbs(gy,gy);
        Cv2.Subtract(gx,gy,grad);
        using var unblurred=grad.Clone();
        Cv2.Blur(grad,grad,new Size(7*unit,3*unit));
        Cv2.Threshold(grad,binary,62,255,ThresholdTypes.Binary);
        using var kw=Cv2.GetStructuringElement(MorphShapes.Rect,new Size(14*unit,3*unit));
        using var kh=Cv2.GetStructuringElement(MorphShapes.Rect,new Size(3*unit,10*unit));
        Cv2.MorphologyEx(binary,binary,MorphTypes.Close,kw);
        Cv2.MorphologyEx(binary,binary,MorphTypes.Open,kh);
        Cv2.FindContours(binary,out Point[][] cc,out _,RetrievalModes.External,ContourApproximationModes.ApproxSimple);
        List<ReadCode> hits=[];
        var bands=cc.OrderByDescending(c=>Cv2.ContourArea(c)).Take(36).Select(Cv2.BoundingRect).ToList();
        // On clean high-resolution labels, long EAN bars can break up into
        // tall strips when the blurred gradient misses wide modules. Join
        // the unblurred strokes and decode the complete band as a fallback.
        if(bands.Count(b=>b.Height>50*unit&&b.Width<b.Height)>=3)
        {
            Cv2.Threshold(unblurred,binary,100,255,ThresholdTypes.Binary);
            using var bridge=Cv2.GetStructuringElement(MorphShapes.Rect,new Size(36*unit,3*unit));
            using var tall=Cv2.GetStructuringElement(MorphShapes.Rect,new Size(3*unit,22*unit));
            Cv2.MorphologyEx(binary,binary,MorphTypes.Close,bridge);
            Cv2.MorphologyEx(binary,binary,MorphTypes.Open,tall);
            Cv2.FindContours(binary,out Point[][] joined,out _,RetrievalModes.External,ContourApproximationModes.ApproxSimple);
            bands.AddRange(joined.Select(Cv2.BoundingRect).Where(b=>b.Height>50*unit&&b.Width>1.22*b.Height).OrderByDescending(b=>b.Width).Take(8));
        }
        foreach(var b in bands.SelectMany(rect=>SplitSymbols(unblurred,rect,unit)))
        {
            if(b.Width<60||b.Height<9||b.Width<b.Height*1.22||b.Width>45*b.Height)continue;
            int margin=Math.Max(15,b.Width/10);
            Rect crop=Geometry.Clip(new(b.X-margin,b.Y,b.Width+2*margin,b.Height),gray);
            using var src=new Mat(gray,crop);
            // Provide a quiet zone at the crop boundary even for tightly cropped input photos.
            using Mat padded=new();
            Cv2.CopyMakeBorder(src,padded,0,0,18,18,BorderTypes.Constant,Scalar.All(255));
            var result=Decode(padded);
            using var reversed=new Mat();
            if(result==null&&Cv2.Mean(src).Val0<145)
            {
                Cv2.BitwiseNot(src,reversed);
                Cv2.CopyMakeBorder(reversed,padded,0,0,18,18,BorderTypes.Constant,Scalar.White);
                result=Decode(padded);
            }
            if(result==null)continue;
            var (type,text)=From(result);
            if(hits.Any(hit=>hit.Text==text&&Math.Abs(hit.Region.CY-(b.Y+b.Height*.5))<b.Height*.5&&
                Math.Abs(hit.Region.CX-(b.X+b.Width*.5))<b.Width*.5))continue;
            var ink=Refine(reversed.Empty()?src:reversed,b.X-crop.X,b.Width);
            hits.Add(new(type,text,new(crop.X+ink.X,b.Y,ink.Width,b.Height)));
        }
        return hits.OrderBy(h=>h.Region.CY).ToList();
    }
    // A panel edge in the quiet gap can connect the two neighbouring
    // symbols during morphology. Split at long intervals without bar edges.
    static IEnumerable<Rect> SplitSymbols(Mat gradient,Rect rect,int unit)
    {
        if(rect.Width<160||rect.Height<10||rect.Width<rect.Height*3){yield return rect;yield break;}
        using var band=new Mat(gradient,new Rect(rect.X,rect.Y+rect.Height/3,rect.Width,rect.Height/3));
        using var columns=new Mat();
        Cv2.Reduce(band,columns,ReduceDimension.Row,ReduceTypes.Avg,MatType.CV_32F);
        columns.GetArray(out float[] edge);
        int low=0;
        for(int i=0;i<edge.Length;)
        {
            if(edge[i]>40){i++;continue;}
            int pos=i;
            while(i<edge.Length&&edge[i]<=40)i++;
            if(i-pos<Math.Max(9*unit,rect.Height*.19)||pos-low<60||edge.Length-i<60)continue;
            yield return new Rect(rect.X+low,rect.Y,pos-low,rect.Height);
            low=i;
        }
        yield return new Rect(rect.X+low,rect.Y,rect.Width-low,rect.Height);
    }
    // Include QR codes as separate fields on templates that also contain linear numbers.
    public static List<ReadCode> LocateQr(Mat gray)
    {
        int n=gray.Width*gray.Height;
        var bytes=new byte[n]; using var data=gray.Clone();
        Marshal.Copy(data.Data,bytes,0,n);
        var results=Reader(true).DecodeMultiple(bytes,gray.Width,gray.Height,RGBLuminanceSource.BitmapFormat.Gray8);
        List<ReadCode> list=[];
        if(results==null)return list;
        foreach(var r in results)
        {
            if(r.ResultPoints.Length<3) continue;
            double x=r.ResultPoints.Min(a=>a.X),y=r.ResultPoints.Min(a=>a.Y);
            double side=Math.Max(r.ResultPoints.Max(a=>a.X)-x,r.ResultPoints.Max(a=>a.Y)-y);
            double module=(r.ResultPoints[0] as ZXing.QrCode.Internal.FinderPattern)?.EstimatedModuleSize??(float)side/20;
            list.Add(new("QR",r.Text,new(x-module*3.5,y-module*3.5,side+7*module,side+7*module)));
        }
        return list;
    }
    public static ReadCode? InArea(Mat gray,Element e,double w,double h)
    {
        var region=new Mark(e.X,e.Y,e.W,e.H);
        var rect=Geometry.Pixels(region.Expand(2.5,1.1),gray,w,h);
        if(rect.Width<2||rect.Height<2)return null;
        using var part=new Mat(gray,rect);
        var result=Decode(part,e.Kind==Kind.Qr);
        if(result==null)return null;
        var (type,text)=From(result);
        return new(type,text,region);
    }
    static Rect Refine(Mat src,int left,int width)
    {
        using Mat center=new(src,new Rect(0,src.Height/3,src.Width,Math.Max(1,src.Height/3)));
        using Mat mean=new();Cv2.Reduce(center,mean,ReduceDimension.Row,ReduceTypes.Avg,MatType.CV_8U);
        Cv2.Threshold(mean,mean,0,255,ThresholdTypes.Otsu|ThresholdTypes.BinaryInv);
        var r=Cv2.BoundingRect(mean);
        return r.Width>width*.8&&r.Width<width*1.06?r:new(left,0,width,1);
    }
}
