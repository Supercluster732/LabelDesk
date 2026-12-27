using System.IO;
using System.Text.Json;
using LabelDesk;
using LabelDesk.Printing;
using OpenCvSharp;
using SkiaSharp;

// Evidence from the same reference and the two *actual* renderings. Only
// non-device-specific words are included. Pixel pitch is kept across columns.
internal static class LetterProof
{
    record Snippet(string src,double mm,double height,double visible);
    static Snippet Read(Mat src,double pxmm,int cut)
    {
        using var mask=src.Threshold(cut,255,ThresholdTypes.BinaryInv);
        var rect=Cv2.BoundingRect(mask);
        int pad=(int)Math.Round(pxmm*.18);
        int left=Math.Max(0,rect.X-pad),top=Math.Max(0,rect.Y-pad);
        var field=new Rect(left,top,Math.Min(src.Width,rect.Right+pad)-left,Math.Min(src.Height,rect.Bottom+pad)-top);
        using var ink=new Mat(src,field);
        Cv2.ImEncode(".png",ink,out byte[] bytes);
        return new("data:image/png;base64,"+Convert.ToBase64String(bytes),rect.Width/pxmm,rect.Height/pxmm,field.Width/pxmm);
    }
    static Snippet Alternative(Element e,string text,string path)
    {
        using var face=SKTypeface.FromFile(path)??throw new FileNotFoundException(path);
        using var font=new SKFont(face,(float)(Render.Scale*e.TextMm))
            {Subpixel=true,LinearMetrics=true,Hinting=SKFontHinting.None,Edging=SKFontEdging.Antialias};
        if(!font.ContainsGlyphs(text))throw new InvalidDataException("Unusable alternative font");
        using var paint=new SKPaint{Color=SKColors.Black,IsAntialias=true};
        font.MeasureText(text,out var box,paint);
        int w=(int)Math.Ceiling(box.Width)+12,h=(int)Math.Ceiling(box.Height)+12;
        using var bitmap=new SKBitmap(w,h,SKColorType.Gray8,SKAlphaType.Opaque);
        using var canvas=new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        canvas.DrawText(text,6-box.Left,6-box.Top,SKTextAlign.Left,font,paint);
        canvas.Flush();
        using var glyphs=Mat.FromPixelData(h,w,MatType.CV_8UC1,bitmap.GetPixels(),bitmap.RowBytes);
        using var print=glyphs.Threshold(144,255,ThresholdTypes.Binary);
        return Read(print,Render.Scale,127);
    }
    public static int Run()
    {
        var t=Library.Read(Path.Combine(AppContext.BaseDirectory,"assets","Enjoy100.tlabel"));
        var values=t.Sample();values["date"]="2026.09";
        string dir=Path.GetFullPath(".work/verify");
        Mat Decode(string path)=>Cv2.ImDecode(File.ReadAllBytes(Path.Combine(dir,path)),ImreadModes.Grayscale);
        using var photo=Decode("aligned.png");
        using var native=Decode("unitproof/proof.png");
        using var work=Decode("label.png");
        (string name,int x,int y,int right,int bottom)[] areas=[
            ("品名",498,215,765,245),("产品类别",500,181,668,216),("制造商",16,369,208,397),
            ("产地",213,369,335,397),("网络版本",775,216,877,245),("型号",554,300,685,330),
            ("容量",498,246,600,273),("合格日期",772,498,855,524)];
        var result=new List<object>();
        string[] paths=[".work/fonts/HarmonyOS_SansSC_Light.ttf",".work/fonts/HarmonyOS_SansSC_Medium.ttf",
            ".work/fonts/HarmonyOS_SansSC_Semibold.ttf",Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts),"msyh.ttc"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts),"simhei.ttf")];
        foreach(var (name,x,y,right,bottom) in areas)
        {
            var p=t.Elements.Single(e=>e.Name==name);
            var text=p.Resolve(values);
            Snippet Actual(Mat image)
            {
                int X(int v)=>(int)Math.Round(v*image.Width/900d);
                int Y(int v)=>(int)Math.Round(v*image.Height/600d);
                using var patch=new Mat(image,new Rect(X(x),Y(y),X(right)-X(x),Y(bottom)-Y(y)));
                return Read(patch,image.Width/75d,image.Width==900?124:127);
            }
            var images=new[]{Actual(photo),Actual(native),Actual(work)}.Concat(paths.Select(f=>Alternative(p,text,f))).ToArray();
            if(images.Max(q=>q.mm)>22||images.Max(q=>q.height)>2.5)throw new InvalidDataException(name);
            Console.WriteLine(name+" "+string.Join("  ",images.Take(3).Select(i=>$"{i.mm:F2}")));
            result.Add(new{name,size=p.TextMm,images});
        }
        string html=File.ReadAllText("Check/LetterProof.html").Replace("/*ROWS*/null",JsonSerializer.Serialize(result));
        File.WriteAllText(Path.Combine(dir,"measure","字形对照.html"),html);
        return 0;
    }
}
