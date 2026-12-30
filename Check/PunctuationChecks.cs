using LabelDesk;
using LabelDesk.Vision;
using LabelDesk.Printing;
using OpenCvSharp;
using SkiaSharp;

internal static class PunctuationChecks
{
    public static int Run(string? original=null)
    {
        const string family="Microsoft YaHei";
        Dictionary<string,string> data=new(){{"color","蓝色"},{"model","AB-20"}};
        int failures=0;
        void Test(string read,string expected,bool inverse=false,string? photographed=null)
        {
            var e=new Element{Kind=Kind.Text,Font=family,Content=expected};
            string text=photographed??e.Resolve(data);
            using var font=new SKFont(Render.Face(family,false),31){Subpixel=true,LinearMetrics=true,Hinting=SKFontHinting.None};
            font.MeasureText(text,out var box);
            using var bmp=new SKBitmap((int)Math.Ceiling(box.Width)+12,52,SKColorType.Gray8,SKAlphaType.Opaque);
            using var canvas=new SKCanvas(bmp);
            using var pen=new SKPaint{Color=inverse?SKColors.White:SKColors.Black,IsAntialias=true};
            canvas.Clear(inverse?SKColors.Black:SKColors.White);
            canvas.DrawText(text,6-box.Left,6-box.Top,SKTextAlign.Left,font,pen);canvas.Flush();
            using var raw=Mat.FromPixelData(bmp.Height,bmp.Width,MatType.CV_8UC1,bmp.GetPixels(),bmp.RowBytes);
            using var gray=raw.GaussianBlur(new Size(5,5),.9);
            if(inverse)Cv2.BitwiseNot(gray,gray); // Analyzer supplies dark ink to Designer
            using var mask=gray.Threshold(0,255,ThresholdTypes.BinaryInv|ThresholdTypes.Otsu);
            var photo=new PhotoType(gray,mask,gray.Width/15d,gray.Height/15d);
            var ink=photo.Ink(new Mark(0,0,gray.Width/15d,gray.Height/15d),false);
            e.Content=read;
            photo.FitPunctuation(e,data,ink);
            if(e.Content!=expected){Console.WriteLine($"FAIL {expected} => {e.Content}");failures++;}
            else Console.WriteLine($"PASS {expected}");
        }
        Test("颜色:{color}","颜色：{color}");
        Test("颜色:{color}","颜色: {color}",true);
        Test("型号: {model}","型号:{model}");
        Test("型号: {model}","型号：{model}");
        Test("查询网址:https://example.org:8080/v1.2","查询网址: https://example.org:8080/v1.2");
        Test("查询网址:https://example.org","查询网址:https://example.org");
        Test("https://example.org:8080/中文(示例)?id=1","https://example.org:8080/中文(示例)?id=1",
            photographed:"https://example.org:8080/中文（示例）？id=1");
        Test("www.example.org/中文,示例","www.example.org/中文,示例",photographed:"www.example.org/中文，示例");
        Test("示例;说明","示例；说明");
        Test("提示!","提示！");
        Test("确认?","确认？");
        Test("中文,说明","中文，说明");
        Test("版本(测试)","版本（测试）");
        Test("CMIIT ID:TEST","CMIIT ID: TEST");
        Test("12:30:10","12:30:10");
        Test("S/N:DEMO","S/N:DEMO");
        if(original!=null&&!CheckUrl(original))failures++;
        return failures;
    }

    // Optional local 75 x 50 mm sample used by the boundary checks. Compare
    // the visible URL, including the stem above the initial descender.
    static bool CheckUrl(string original)
    {
        using var reader=new Analyzer();
        var scan=reader.Read(original,[],width:75,height:50);
        var draft=Designer.Draft(scan,[],false);
        using var source=Cv2.ImDecode(scan.Aligned,ImreadModes.Grayscale);
        using var png=Cv2.ImDecode(Render.Make(draft,scan.Values).Png(),ImreadModes.Grayscale);
        static (double before,double after,double first,double last) Measure(Mat image)
        {
            int x=(int)Math.Round(.66*image.Width);
            int top=(int)Math.Round(.792*image.Height),end=(int)Math.Round(.835*image.Height);
            using var strip=new Mat(image,new Rect(0,top,x,end-top));
            using var ink=strip.Threshold(0,255,ThresholdTypes.BinaryInv|ThresholdTypes.Otsu);
            using var row=new Mat();
            Cv2.Reduce(ink,row,ReduceDimension.Row,ReduceTypes.Max,MatType.CV_8U);
            row.GetArray(out byte[] a);
            var runs=new List<(int left,int end)>();
            for(int i=0;i<x;)
            {
                if(a[i]==0){i++;continue;}
                int start=i;
                while(i<x&&a[i]!=0)i++;
                runs.Add((start,i));
            }
            int c=runs.FindIndex(p=>Math.Abs(p.left/(double)image.Width-.338)<.012&&p.end-p.left<=.006*image.Width);
            if(c<1||c+1>=runs.Count)throw new InvalidOperationException("Missing URL separator");
            double mm=75d/image.Width;
            return ((runs[c].left-runs[c-1].end)*mm,(runs[c+1].left-runs[c].end)*mm,
                    runs[c+1].left*mm,runs[^1].end*mm);
        }
        var a=Measure(source);var b=Measure(png);
        bool ok=Math.Abs(a.before-b.before)<.13&&Math.Abs(a.after-b.after)<.16&&
                Math.Abs(a.first-b.first)<.26&&Math.Abs(a.last-b.last)<.26;
        Console.WriteLine($"{(ok?"PASS":"FAIL")} URL gaps and ends (mm) {a.before:F3} {a.after:F3} {a.first:F3} {a.last:F3} -> {b.before:F3} {b.after:F3} {b.first:F3} {b.last:F3}");
        return ok;
    }
}
