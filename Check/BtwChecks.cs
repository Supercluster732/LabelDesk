using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;
using LabelDesk;
using LabelDesk.Printing;
using LabelDesk.Vision;
using OpenCvSharp;

// Black-box tests against an actual saved document. Never alter the supplied file.
internal static class BtwChecks
{
    static object Invoke(object o, string name, params object[] args) =>
        o.GetType().InvokeMember(name, BindingFlags.InvokeMethod | BindingFlags.OptionalParamBinding |
            BindingFlags.Public | BindingFlags.Instance, null, o, args)!;
    static readonly (string Old, string Next, Rect Bars, Rect Caption, int Width)[] Samples =
    [
        ("000000000000018","000000000000034",new(0,70,945,78),new(182,175,520,56),800),
        ("TEST000000000000","EDIT000000000111",new(0,257,945,80),new(140,359,565,58),844),
        ("000000000000026","000000000000042",new(0,438,945,80),new(182,547,520,60),800),
        ("2000000000008","2000000000015",new(965,68,805,168),new(985,292,753,64),665)
    ];
    static void Open(string path,Action<dynamic> work)
    {
        dynamic app=Activator.CreateInstance(Type.GetTypeFromProgID("BarTender.Application")!)!;
        dynamic docs=app.Formats;
        bool empty=docs.Count==0;
        try
        {
            if(!empty)throw new InvalidOperationException("Expected an empty test instance");
            dynamic doc=Invoke(docs,"Open",path,false,"TSC TX610");
            try{work(doc);}
            finally{Invoke(doc,"Close",1);Marshal.ReleaseComObject(doc);}
        }
        finally
        {
            Marshal.ReleaseComObject(docs);
            try{if(empty)Invoke(app,"Quit",1);}finally{Marshal.ReleaseComObject(app);}
        }
    }
    public static int Second()
    {
        var t=new Layout{Title="换款 TEST",Width=65,Height=42,Approved=true,SnLength=10,
            Match=new(){["model"]="LD-02",["ean"]="2000000000015"},
            Elements=[
                new(){Name="二维码",Kind=Kind.Qr,Content="{batch}",X=48,Y=3,W=13,H=13,Dots=10,Caption=false},
                new(){Name="型号",Content="型号:{model}",X=3,Y=2,W=27,H=3,TextMm=2.2},
                new(){Name="序列号",Kind=Kind.Code128,Content="{sn}",Prefix="S/N:",X=3,Y=9,W=40,H=6,TextMm=2.1,Dots=5},
                new(){Name="商品码",Kind=Kind.Ean13,Content="{ean}",X=4,Y=23,W=38,H=10,TextMm=2.1,Dots=8},
                new(){Name="提示",Content="测试标签",Frame=true,X=45,Y=25,W=17,H=4,TextMm=2.4,Center=true},
                new(){Name="测试",Content="{demo}",Frame=true,X=45,Y=31,W=17,H=4,TextMm=2.2,Center=true}
            ]};
        var values=t.Sample();values["demo"]="";values["batch"]="LD-26-02";
        var dir=Path.GetFullPath(".work/verify/second");
        Directory.CreateDirectory(dir);
        var path=Path.Combine(dir,"second.btw");
        var msg=Btw.Export(new(t,values,"TSC TX610",2.6,path,false),dir);
        Console.WriteLine(msg);
        using var image=Cv2.ImRead(Path.Combine(dir,"proof.png"),ImreadModes.Grayscale);
        bool ok=image.Width==1535&&image.Height==992&&msg.Contains("7 个独立对象")&&msg.Contains("3 个条码");
        using var empty=new Mat(image,new Rect(1040,725,450,115));
        ok&=Cv2.CountNonZero(empty)==empty.Width*empty.Height;
        Console.WriteLine((ok?"PASS":"FAIL")+" 65x42 mm, reordered fields, editable QR, no demo or empty frame");
        return ok?0:1;
    }
    public static int Edit(string path)
    {
        string dir=Path.GetFullPath(".work/verify/edit-"+Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        string seed=Path.Combine(dir,"source.btw"),saved=Path.Combine(dir,"edited.btw");
        File.Copy(path,seed);
        Console.WriteLine("Evidence "+dir);
        int failed=0;
        void Test(bool ok,string label)
        {
            Console.WriteLine((ok?"PASS ":"FAIL ")+label);
            if(!ok)failed++;
        }
        string before=Path.Combine(dir,"before.png"),after=Path.Combine(dir,"after.png");
        Open(seed,doc=>Invoke(doc,"ExportToFile",before,"PNG",4,1,2));
        Open(seed,doc=>{
            object objs=doc.Objects;
            var xml=XElement.Parse((string)Invoke(objs,"ExportDataSourceValuesToXML"));
            int count=0;
            foreach(var item in xml.Descendants("Object").Where(x=>(string?)x.Attribute("Type")=="1"))
            {
                var val=item.Element("SubString")!.Element("Value")!;
                string old=Encoding.Unicode.GetString(Convert.FromBase64String(val.Value));
                if(old=="TEST000000000001")old="TEST000000000000";
                var sample=Samples.SingleOrDefault(s=>s.Old==old);
                if(sample.Next==null)continue;
                val.Value=Convert.ToBase64String(Encoding.Unicode.GetBytes(sample.Next));
                count++;
            }
            Test(count==4 && (bool)Invoke(objs,"ImportDataSourceValuesFromXML",xml.ToString(SaveOptions.DisableFormatting)),"edit just four barcode data sources");
            Invoke(doc,"SaveAs",saved,true);
            Marshal.ReleaseComObject(objs);
        });
        Open(saved,doc=>Invoke(doc,"ExportToFile",after,"PNG",4,1,2));
        {
            using var a=Cv2.ImRead(before,ImreadModes.Grayscale);
            using var b=Cv2.ImRead(after,ImreadModes.Grayscale);
            Test(b.Width==1772 && b.Height==1181,"75 x 50 mm at 600 dpi");
            int i=0;
            foreach(var s in Samples)
            {
                i++;
                using var area=new Mat(b,s.Bars);
                var decoded=Codecs.Decode(area);
                Test(decoded?.Text==s.Next,$"barcode {i} re-decodes changed value");
                using var black=area.Threshold(128,255,ThresholdTypes.BinaryInv);
                var ink=Cv2.BoundingRect(black);
                Test(Math.Abs(ink.Width-s.Width)<=2,$"barcode {i} width {ink.Width} dots");
                using var cap1=new Mat(a,s.Caption);
                using var cap2=new Mat(b,s.Caption);
                using var diff=new Mat();
                Cv2.Absdiff(cap1,cap2,diff);
                Test(Cv2.CountNonZero(diff)>100,$"caption {i} changes with its code");
            }
            using var mark=new Mat(b,new Rect(1510,348,215,83));
            using var bw=mark.Threshold(128,255,ThresholdTypes.BinaryInv);
            Cv2.FindContours(bw,out Point[][] shapes,out _,RetrievalModes.External,ContourApproximationModes.ApproxSimple);
            Test(shapes.Any(s=>Cv2.ContourArea(s)>6900),"demo badge has closed frame");
            foreach(var bounds in new[]{new Rect(52,176,113,46),new Rect(53,358,79,51),new Rect(53,546,112,44)})
            {
                using var title1=new Mat(a,bounds);
                using var title2=new Mat(b,bounds);
                Test(Cv2.Norm(title1,title2,NormTypes.L1)==0,"field prefix stays fixed");
            }
            using var logo=new Mat(a,new Rect(960,850,270,216));
            using var ccc=logo.Threshold(128,255,ThresholdTypes.BinaryInv);
            var size=Cv2.BoundingRect(ccc);
            Test(Math.Abs(size.Width-248)<=3&&Math.Abs(size.Height-187)<=3,$"CCC dimensions {size.Width} x {size.Height}");
            return failed;
        }
    }
}
