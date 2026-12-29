using System.IO;
using LabelDesk;
using LabelDesk.Printing;
using LabelDesk.Vision;
using OpenCvSharp;

internal static class CaptionChecks
{
    const string Output=".work/verify/captions";
    static void Require(bool ok,string reason)
    {
        if(!ok)throw new InvalidDataException(reason);
    }
    static Rect Ink(Mat image,Rect region)
    {
        using var part=new Mat(image,region);
        using var mask=part.Threshold(127,255,ThresholdTypes.BinaryInv);
        var box=Cv2.BoundingRect(mask);
        return new(region.X+box.X,region.Y+box.Y,box.Width,box.Height);
    }
    // Derive the actual origin from the bars, never the element's caption setting.
    static (int start,int end) Compare(Mat before,Mat after,Element p,Mat delta)
    {
        int bx=Render.Px(p.X),by=Render.Px(p.Y),bh=Render.Px(p.H);
        var band=new Rect(bx-10,by+bh/3,Render.Px(p.W)+12,bh/3);
        int origin=Ink(after,band).X;
        int top=by+bh+Render.Px(.12+p.CaptionY);
        var row=new Rect(Math.Max(0,bx-30),top,Render.Px(p.W)+30,Render.Px(p.TextMm));
        var a=Ink(before,row);var b=Ink(after,row);
        Require(a.Width>0&&b.Width>0&&a.Right==b.Right&&a.Y==b.Y&&a.Height==b.Height,
            $"right or vertical drift {a} -> {b}");
        using var changed=new Mat(delta,row);
        changed.SetTo(Scalar.Black);
        return (a.X-origin,b.X-origin);
    }
    static void Verify(Layout t,Dictionary<string,string> values,string name,string? reference=null,bool known=false)
    {
        var old=t.Copy();
        foreach(var e in old.Elements)e.RasterCaptionInsetMm=null;
        var original=Render.Make(old,values);
        var adjusted=Render.Make(t,values);
        Require(original.Errors.Count+adjusted.Errors.Count==0,"field or barcode verification failed");
        using var a=original.Mat();
        using var b=adjusted.Mat();
        using var diff=new Mat();
        if(reference!=null&&File.Exists(reference)){
            using var prev=Cv2.ImDecode(File.ReadAllBytes(reference),ImreadModes.Grayscale);
            Cv2.Absdiff(prev,a,diff);
            Require(Cv2.CountNonZero(diff)==0,"baseline is different from previously delivered PNG");
        }
        Cv2.Absdiff(a,b,diff);
        var rows=t.Elements.Where(e=>e.Kind==Kind.Code128&&e.Caption).ToList();
        Require(rows.Count>0&&(!known||rows.Count==3),"caption count");
        foreach(var p in rows){
            var (start,end)=Compare(a,b,p,diff);
            Console.WriteLine($"{name} {p.Prefix} {start}->{end} dots, goal={p.RasterCaptionInsetMm} mm, review={p.NeedsReview}");
            if(!known&&p.RasterCaptionInsetMm==null)Require(p.NeedsReview&&start==end,"ambiguous caption");
            else Require(p.RasterCaptionInsetMm is double inset&&end==Render.Px(inset)&&(!known||end==4),"target mismatch");
        }
        Require(Cv2.CountNonZero(diff)==0,"pixels outside captions changed");
        string path=Path.Combine(Output,name);
        t.FontVersions=Render.FontVersions(t);
        Library.Export(t,path+".tlabel");
        var copy=Library.Read(path+".tlabel");
        Require(adjusted.Gray.SequenceEqual(Render.Make(copy,values).Gray),"template round trip");
        File.WriteAllBytes(path+".png",adjusted.Png());
        File.WriteAllBytes(path+"-before.png",original.Png());
        Console.WriteLine($"PASS {name} right/top/bottom locked, no outside changes, barcode decode and reload");
    }
    public static int Photo(string path,bool known)
    {
        Directory.CreateDirectory(Output);
        using var analyzer=new Analyzer();
        var scan=analyzer.Read(path,[],width:75,height:50);
        var draft=Designer.Draft(scan,[],false);
        var template=Library.Read("LabelDesk/assets/Enjoy100.tlabel");
        string local="../单机输出/畅享100ProMax-v4/";
        if(known)Verify(template,scan.Values,"reference",local+"独立打印-600dpi.png",true);
        Library.CheckSource(draft,scan);
        // Keep the pixel lock for both previously delivered layouts. A fresh
        // reconstruction also gets a local before/after check, independently
        // of improvements to unrelated text and logo detection in V2.
        string prior="../单机输出/PNG对齐/原照自动制模.tlabel";
        if(known&&File.Exists(prior))
            Verify(Library.Read(prior),scan.Values,"legacy-draft",local+"自动制模对照/原照自动制模-独立点阵.png",true);
        Verify(draft,scan.Values,known?"draft-v2":"trial",null,known);
        return 0;
    }
    // Simulate the mismatch between a photographic module width and its
    // whole-dot reconstruction. Keep the ink truth independent of the fitter.
    static int Exercise(string family,double size,string prefix,string value,int dots,int shift)
    {
        var p=new Element{Name="sample",Content="{batch}",Kind=Kind.Code128,Prefix=prefix,
            Font=family,TextMm=size,CaptionX=.31,X=5,Y=2.1,W=57,H=4.9,Dots=dots};
        var t=new Layout{Width=66,Height=13,Elements=[p]};
        var values=new Dictionary<string,string>{{"batch",value}};
        var baseline=Render.Make(t,values);
        Require(baseline.Errors.Count==0,string.Join(" ",baseline.Errors));
        using var original=baseline.Mat();
        using var scene=original.Clone();
        int x=Render.Px(p.X),y=Render.Px(p.Y),h=Render.Px(p.H);
        var modules=Codecs.Encode(p.Kind,value);
        int w=dots*modules.Width;
        Cv2.Rectangle(scene,new Rect(x-20,y,w+40,h),Scalar.White,-1);
        int Edge(int i)=>x+shift+(int)Math.Round((w-2.0*shift)*i/modules.Width);
        for(int i=0;i<modules.Width;i++)
            if(modules[i,0])Cv2.Rectangle(scene,new Rect(Edge(i),y,Edge(i+1)-Edge(i),h),Scalar.Black,-1);
        var bars=new Mark(Render.Mm(x+shift),Render.Mm(y),Render.Mm(w-2*shift),Render.Mm(h));
        int count=0;
        foreach(int density in new[]{12,17,23})
        {
            using var frame=scene.Resize(new Size((int)t.Width*density,(int)t.Height*density),0,0,InterpolationFlags.Area);
            Cv2.GaussianBlur(frame,frame,new Size(3,3),.52);
            frame.ConvertTo(frame,MatType.CV_8UC1,density==17?.52:.77,20);
            var measured=CaptionMeasure.Inset(frame,t.Width,t.Height,bars,p,prefix+value);
            var id=$"{family} {size} {prefix} {dots}d shift={shift} density={density}";
            Require(measured.HasValue,"no estimate "+id);
            p.RasterCaptionInsetMm=measured;
            var printed=Render.Make(t,values);
            Require(printed.Errors.Count==0,"render "+id);
            using var actual=printed.Mat();
            using var diff=new Mat();
            Cv2.Absdiff(original,actual,diff);
            var (start,end)=Compare(original,actual,p,diff);
            int target=Render.Px(measured!.Value);
            Require(Cv2.CountNonZero(diff)==0,"outside caption "+id);
            Require(Math.Abs(end-(start-shift))<=Math.Ceiling(Render.Scale/density),
                $"beyond source resolution {id}, before={start} expected={start-shift} measured={target} actual={end}");
            Require(end==target,$"raster mismatch {id}, before={start} target={target} actual={end}");
            count++;
        }
        using var lowContrast=new Mat();
        scene.ConvertTo(lowContrast,MatType.CV_8UC1,.10,160);
        Require(CaptionMeasure.Inset(lowContrast,t.Width,t.Height,bars,p,prefix+value)==null,"low contrast");
        return count;
    }
    public static int Run()
    {
        int total=0;
        foreach(string family in new[]{"Arial","Segoe UI","Microsoft YaHei"})
        foreach(var (size,prefix,value,dots) in new[]{
            (1.52,"ID:","W1234567",3),(1.75,"S/N:","TEST000000000001",4),
            (2.10,"MEID:","ABC12345678901",5),(1.86,"IMEI1:","000000000000018",4)})
        foreach(int shift in new[]{-4,0,3,6})total+=Exercise(family,size,prefix,value,dots,shift);
        Console.WriteLine($"PASS {total} synthetic captions, signed shifts, low contrast, edge locks, barcode readback");
        return 0;
    }
}
