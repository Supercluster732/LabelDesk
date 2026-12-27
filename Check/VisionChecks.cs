using OpenCvSharp;
using System.IO;
using LabelDesk;
using LabelDesk.Printing;
using LabelDesk.Vision;
using System.Diagnostics;

internal static class VisionChecks
{
    public static int Run(string photo)
    {
        var timer=Stopwatch.StartNew();
        var dir=".work/verify/variants";
        Directory.CreateDirectory(dir);
        var template=Library.Read("LabelDesk/assets/Enjoy100.tlabel");
        using var analyzer=new Analyzer();
        var first=analyzer.Read(photo,[template]);
        int failed=0;
        void Test(string name,bool ok,string msg="")
        {
            if(!ok)failed++;
            Console.WriteLine($"{(ok?"PASS":"FAIL")} {name} {msg}");
        }
        Test("photo",first.Ready);
        var updated=template.Copy();
        updated.Revision++;
        first.Verified=true;
        first.Check(updated);
        Test("stale revision blocked",!first.Verified&&!first.Ready);
        first.Verified=true;
        first.Check(updated);
        Test("stale revision cannot be confirmed",!first.Ready);
        first.Check(template);
        using var image=Geometry.Load(photo);
        string[] mapped=["imei1","sn","imei2","ean"];
        void Probe(Mat src,string id,bool shouldRead,bool clean=false)
        {
            var file=Path.Combine(dir,id+".png");
            src.SaveImage(file);
            try
            {
                var s=analyzer.Read(file,[template]);
                int same=mapped.Count(k=>s.Values.GetValueOrDefault(k)==first.Values.GetValueOrDefault(k));
                var result=shouldRead?same==4&&(!clean||s.Ready):!s.Ready;
                Test(id,result,$"four={same} orientation={s.Turns} border={s.BorderFound} codes={s.Codes.Count} alerts={string.Join(", ",s.Errors)} time={timer.Elapsed.TotalSeconds:F2}s");
            }catch(Exception ex){Test(id,!shouldRead,ex.Message);}
        }
        foreach(int r in new[]{1,2,3}){using var rotated=image.Clone();Geometry.Rotate(rotated,r);Probe(rotated,"turn"+r,true,true);}
        using(var src=image.Resize(new Size(),.80,.80,InterpolationFlags.Area))Probe(src,"scale80",true);
        using(var light=new Mat()){image.ConvertTo(light,MatType.CV_8UC3,.78,-3);Probe(light,"shadow",true);}
        using(var blur=image.GaussianBlur(new Size(15,15),5))Probe(blur,"blur",false);
        using(var masked=image.Clone())
        {
            Cv2.Rectangle(masked,new Rect(243,597,436,103),Scalar.White,-1);
            Probe(masked,"glare",false);
        }
        using(var tilt=image.Clone())
        {
            using var M=Cv2.GetRotationMatrix2D(new Point2f(image.Width/2,image.Height/2),-6,1);
            Cv2.WarpAffine(image,tilt,M,image.Size(),InterpolationFlags.Cubic);
            Probe(tilt,"tilt",true);
        }
        using(var swapped=image.Clone())
        {
            using var src1=new Mat(image,new Rect(255,510,410,69));
            using var src2=new Mat(image,new Rect(255,694,410,69));
            using var dst1=new Mat(swapped,new Rect(255,510,410,69));
            using var dst2=new Mat(swapped,new Rect(255,694,410,69));
            src1.CopyTo(dst2);src2.CopyTo(dst1);
            Probe(swapped,"swap",false);
        }
        using(var missing=image.Clone())
        {
            Cv2.Rectangle(missing,new Rect(988,661,98,38),new Scalar(199,204,212),-1);
            Probe(missing,"missing-demo",false);
        }
        var raw=Designer.Draft(first,[],false);
        Console.WriteLine("generated "+string.Join(" | ",raw.Elements.Select(p=>p.Name.Length>12?"…":p.Name)));
        var art=Render.Make(raw,first.Values);
        Console.WriteLine("generic errors "+string.Join(",",art.Errors));
        File.WriteAllBytes(dir+"/draft.png",art.Png());
        Test("new layout from real photo",raw.Elements.Count(p=>p.Barcode)==4&&raw.Elements.Count>=20&&raw.Elements.Count(e=>e.Kind==Kind.Image)>=2);
        var text=System.Text.Json.JsonSerializer.Serialize(raw);
        Test("new layout contains no real IMEI/SN",mapped.Take(3).All(k=>!text.Contains(first.Values[k])));
        Layout other=new(){Title="Synthetic 65",Width=65,Height=42,Approved=true,Match=new(){["model"]="TEST-02",["ean"]="2000000000008"},
            Elements=[
                new(){Name="型号",Kind=Kind.Text,Content="型号:{model}",X=3,Y=2,W=27,H=3,TextMm=2.2},
                new(){Name="序列号",Kind=Kind.Code128,Content="{sn}",Prefix="S/N:",X=3,Y=9,W=52,H=6,TextMm=2.1,Dots=5},
                new(){Name="商品码",Kind=Kind.Ean13,Content="{ean}",X=4,Y=23,W=38,H=10,TextMm=2.1,Dots=8},
                new(){Name="提示",Kind=Kind.Text,Content="测试标签",X=45,Y=25,W=17,H=3,TextMm=2.4}
            ]};
        var print=Render.Make(other,other.Sample());
        Test("second layout raster",print.Errors.Count==0,string.Join(",",print.Errors));
        var png=dir+"/other.png";
        File.WriteAllBytes(png,print.Png());
        var second=analyzer.Read(png,[template,other]);
        Console.WriteLine($"second match={second.MatchedId==other.Id} size={second.Width}x{second.Height} codes={string.Join(",",second.Codes.Select(c=>c.Type))}");
        Console.WriteLine("second OCR "+string.Join("|",second.Lines.Select(l=>l.Text)));
        Test("second layout automatic match",second.MatchedId==other.Id&&second.Codes.Count==2&&second.Values.GetValueOrDefault("sn")==other.Sample()["sn"],string.Join(",",second.Errors));
        var made=Designer.Draft(second,[template],false);
        Test("new draft on unknown layout",made.Elements.Count(e=>e.Barcode)==2&&made.Width==65&&made.Height==42);
        return failed;
    }
}
