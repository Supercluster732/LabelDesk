using SkiaSharp;
using OpenCvSharp;
using LabelDesk.Vision;
using System.Windows.Media.Imaging;
namespace LabelDesk.Printing;

public sealed record Raster(int Width,int Height,byte[] Gray,List<string> Errors)
{
    public Mat Mat()=>OpenCvSharp.Mat.FromPixelData(Height,Width,MatType.CV_8UC1,Gray);
    public byte[] Png()
    {
        var source=BitmapSource.Create(Width,Height,Render.Dpi,Render.Dpi,
            System.Windows.Media.PixelFormats.Gray8,null,Gray,Width);
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var buffer=new MemoryStream();
        encoder.Save(buffer);
        return buffer.ToArray();
    }
    public System.Windows.Media.Imaging.BitmapSource Bitmap()
    {
        var src=System.Windows.Media.Imaging.BitmapSource.Create(Width,Height,96,96,System.Windows.Media.PixelFormats.Gray8,null,Gray,Width);
        src.Freeze(); return src;
    }
    public Rect Ink()
    {
        using var m=Mat();using var inv=m.Threshold(127,255,ThresholdTypes.BinaryInv);return Cv2.BoundingRect(inv);
    }
}
public static class Render
{
    public const int Dpi=600;
    public const double Scale=Dpi/25.4;
    public static int Px(double mm)=>(int)Math.Round(mm*Scale);
    public static double Mm(double px)=>px/Scale;
    private static readonly Dictionary<string,SKTypeface> Faces=new();
    internal static SKTypeface Face(string family,bool bold)
    {
        lock(Faces)
        {
            var key=family+(bold?"**":"");
            if(Faces.TryGetValue(key,out var f))return f;
            f=SKFontManager.Default.MatchFamily(family,bold?SKFontStyle.Bold:SKFontStyle.Normal)
                ??throw new InvalidDataException($"缺少字体 {family}，请选择本机字体。");
            if(Faces.Count<120)Faces.Add(key,f);
            return f;
        }
    }
    public static Values FontVersions(Layout t)
    {
        Values result=[];
        foreach(var p in t.Elements.Where(p=>p.Kind==Kind.Text || p.Caption && p.Barcode))
        {
            var key=p.Font+(p.Bold?" · Bold":"");
            if(result.ContainsKey(key))continue;
            var face=Face(p.Font,p.Bold);
            var bytes=face.GetTableData(0x68656164); // OpenType head: version and checksum.
            result[key]=face.FamilyName+" / "+(bytes==null?"system":Convert.ToHexString(bytes.Take(12).ToArray()));
        }
        return result;
    }
    public static void CheckFonts(Layout t)
    {
        var versions=FontVersions(t);
        foreach(var pair in versions)
            if(t.FontVersions.TryGetValue(pair.Key,out var expected)&&expected!=pair.Value)
                throw new InvalidDataException("字体版本不同，请在设计页核对并另存版本："+pair.Key);
    }
    public static double TextWidth(string text,Element p)
    {
        using var font=new SKFont(Face(p.Font,p.Bold),(float)(p.TextMm*Scale))
            {Subpixel=true,LinearMetrics=true,Hinting=SKFontHinting.None};
        return Mm(font.MeasureText(text));
    }
    public static Raster Make(Layout t,Values v,bool verify=true)
    {
        if(t.Width is <10 or >106||t.Height is <8 or >300) throw new InvalidDataException("标签尺寸超出可用范围");
        int width=Px(t.Width),height=Px(t.Height);
        List<string> problems=verify?Fields.Validate(t,v):[];
        using var bm=new SKBitmap(width,height,SKColorType.Gray8,SKAlphaType.Opaque);
        using var c=new SKCanvas(bm);
        using var black=new SKPaint{Color=SKColors.Black,IsAntialias=true};
        using var fill=new SKPaint{Color=SKColors.Black,IsAntialias=false};
        using var stroke=new SKPaint{Style=SKPaintStyle.Stroke,Color=SKColors.Black,IsAntialias=true,StrokeJoin=SKStrokeJoin.Round};
        c.Clear(SKColors.White);
        List<(Element p,Rect rect,string value,int spaceL,int spaceR)> symbols=[];
        void Text(Element p,string value,int x,int y,int w,int h,bool centered=false,bool framed=false)
        {
            if(string.IsNullOrEmpty(value))return;
            using var font=new SKFont(Face(p.Font,p.Bold),(float)(p.TextMm*Scale))
                {Subpixel=true,LinearMetrics=true,Hinting=SKFontHinting.None,Edging=SKFontEdging.Antialias};
            if(!font.ContainsGlyphs(value))problems.Add(p.Name+" 有字体不支持的字符");
            double margin=framed?Math.Max(Px(p.Stroke)+1,4):0;
            float available=(float)(w-2*margin);
            font.MeasureText(value,out var bounds,black);
            if(bounds.Width<=0||available<=0)return;
            float factor=available/bounds.Width;
            if(factor<.88f || bounds.Height>h-2*margin+2)problems.Add(p.Name+" 字超出框，请加宽或调整字号");
            if(factor<1 && factor>=.88f)font.ScaleX=factor;
            font.MeasureText(value,out bounds,black);
            float drawX=(float)(x+(centered?(w-bounds.Width)*.5:margin)-bounds.Left);
            float baseline=y+(h-bounds.Height)/2-bounds.Top;
            c.DrawText(value,drawX,baseline,SKTextAlign.Left,font,black);
        }
        foreach(Element p in t.Elements)
        {
            var value=p.Resolve(v);
            if(p.Kind==Kind.Text&&value.Length==0)continue;
            int x=Px(p.X),y=Px(p.Y),w=Px(p.W),h=Px(p.H);
            if(x<0||y<0||x+w>width+1||y+Px(p.TotalH)>height+1)problems.Add(p.Name+" 越过标签边缘");
            if(w<=0||h<=0||p.TextMm<=0||p.Dots<1){problems.Add(p.Name+" 尺寸无效");continue;}
            stroke.StrokeWidth=Math.Max(1,Px(p.Stroke));
            float inset=stroke.StrokeWidth/2;
            if(p.Frame||p.Kind==Kind.Box)c.DrawRect(x+inset,y+inset,w-2*inset,h-2*inset,stroke);
            try
            {
                if(p.Kind==Kind.Text)Text(p,value,x,y,w,h,p.Center,p.Frame);
                if(p.Kind==Kind.Triangle)
                {
                    using var path=new SKPath();
                    path.MoveTo(x+w/2f,y+inset);path.LineTo(x+w-inset,y+h-inset);path.LineTo(x+inset,y+h-inset);
                    path.Close();c.DrawPath(path,stroke);
                }
                if(p.Kind==Kind.Image && p.Vector!=null)Symbols.Draw(c,p.Vector,SKRect.Create(x,y,w,h),black);
                else if(p.Kind==Kind.Image)
                {
                    using var image=SKBitmap.Decode(Convert.FromBase64String(p.Mask??""));
                    if(image==null)throw new InvalidDataException("透明图标缺失");
                    c.DrawBitmap(image,SKRect.Create(x,y,w,h),black);
                }
                if(!p.Barcode||string.IsNullOrEmpty(value))continue;
                var matrix=Codecs.Encode(p.Kind,value);
                int d=p.Dots;
                bool qr=p.Kind==Kind.Qr,ean=p.Kind==Kind.Ean13;
                int actual=d*matrix.Width;
                if(actual>w+2||qr&&actual>h+2)problems.Add($"{p.Name} 需要 {Mm(actual):0.00} mm，请调宽或修改模块点数");
                if(x+actual>width||y+h>height) problems.Add(p.Name+" 条码超出标签");
                if(qr)h=actual;
                int extra=ean&&p.Caption?Px(.52):0;
                for(int j=0;j<matrix.Height;j++)
                for(int i=0;i<matrix.Width;i++)
                    if(matrix[i,j])
                    {
                        bool guard=ean&&(i<3||i>=92||i>=45&&i<50);
                        c.DrawRect(x+i*d,y+j*d,d,qr?d:h+(guard?extra:0),fill);
                    }
                if(p.Caption&&!qr)
                {
                    int ty=y+h+Px(.12+p.CaptionY),th=Px(p.TextMm);
                    if(ean)
                    {
                        Text(p,value[..1],x-11*d+(int)Math.Round(.64*d),ty,8*d,th,true);
                        // Optical inset for the digit groups on either side of the centre guard.
                        for(int i=1;i<13;i++)
                            Text(p,value.Substring(i,1),x+(3+(i-1)*7+(i>6?5:0))*d+
                                (int)Math.Round((i>6?-.48:.81)*d),ty,7*d,th,true);
                    }
                    else Text(p,p.Prefix+value,x+Px(p.CaptionX),ty,w-Px(p.CaptionX),th);
                }
                symbols.Add((p,new(x,y,actual,h),value,(qr?4:ean?11:10)*d,(qr?4:ean?7:10)*d));
            }
            catch(Exception ex){problems.Add(p.Name+" · "+ex.Message);}
        }
        c.Flush();
        byte[] gray=Pixels(bm);
        var result=new Raster(width,height,gray,problems);
        if(verify)
        {
            CheckFonts(t);
            using Mat image=result.Mat();
            foreach(var (p,r,expected,l,rr) in symbols)
            {
                int q=p.Kind==Kind.Qr?l:0;
                var area=new Rect(r.X-l,r.Y-q,r.Width+l+rr,r.Height+2*q);
                if(Geometry.Clip(area,image)!=area){problems.Add(p.Name+" 条码静区超出标签");continue;}
                using var patch=new Mat(image,area);
                using var inner=new Mat(image,r);
                if(Cv2.CountNonZero(patch)-Cv2.CountNonZero(inner)!=area.Width*area.Height-r.Width*r.Height)
                    problems.Add(p.Name+" 周围静区被遮挡");
                var decoded=Codecs.Decode(patch,p.Kind==Kind.Qr,false);
                string? actual=decoded?.Text;
                if(decoded?.BarcodeFormat==ZXing.BarcodeFormat.UPC_A)actual="0"+actual;
                if(actual!=expected)problems.Add(p.Name+" 点阵回读失败");
            }
        }
        return result;
    }
    public static unsafe byte[] Pixels(SKBitmap bm)
    {
        var output=new byte[bm.Width*bm.Height];int w=bm.Width,h=bm.Height,row=bm.RowBytes;
        var start=(byte*)bm.GetPixels();
        for(int i=0;i<h;i++)for(int j=0;j<w;j++)output[i*w+j]=start[i*row+j]<145?(byte)0:(byte)255;
        return output;
    }
}
