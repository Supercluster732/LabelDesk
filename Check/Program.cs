using System.IO;
using LabelDesk;
using LabelDesk.Vision;
using OpenCvSharp;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;

class Verify
{
    [STAThread] static int Main(string[] args)
    {
        Console.OutputEncoding=System.Text.Encoding.UTF8;
        var clock=Stopwatch.StartNew();
        string Photo()=>Directory.Exists("../example") && Directory.EnumerateFiles("../example","*.jpg").FirstOrDefault() is string path
            ? path : throw new FileNotFoundException("此项需要本机样本，请将测试照片放在仓库同级的 example 目录中。");
        Directory.CreateDirectory(".work/verify");
        if(args.FirstOrDefault()=="bt-edit")return BtwChecks.Edit(args[1]);
        if(args.FirstOrDefault()=="bt-second")return BtwChecks.Second();
        if(args.FirstOrDefault()=="punctuation")return PunctuationChecks.Run(args.ElementAtOrDefault(1));
        if(args.FirstOrDefault()=="manage")return Gui.Manage();
        if(args.FirstOrDefault()=="workflow")return WorkflowChecks.Run();
        if(args.FirstOrDefault()=="captions")return CaptionChecks.Run();
        if(args.FirstOrDefault()=="new-layouts")return NewLayouts.Run(args.Skip(1).ToArray());
        if(args.FirstOrDefault()=="modules")return ModuleChecks.Run();
        if(args.FirstOrDefault()=="photo-reuse")return PhotoSet.Reuse(args.Skip(1).ToArray());
        if(args.FirstOrDefault()=="boundaries")return BoundaryChecks.Run(args[1]);
        if(args.FirstOrDefault()=="photo-set")return PhotoSet.Run(args.Skip(1).ToArray());
        if(args.FirstOrDefault()=="captions-photo")return CaptionChecks.Photo(args.Length>1?args[1]:Photo(),args.Length==1);
        if(args.FirstOrDefault()=="type-study")return TypeStudy.Run(args.Contains("parts"));
        if(args.FirstOrDefault()=="compare")return Comparison.Run();
        if(args.FirstOrDefault()=="driver-proof")return DriverProof.Run();
        if(args.FirstOrDefault()=="delivery-png")return DeliveryCheck.Run(Photo(),pngOnly:true);
        if(args.FirstOrDefault()=="delivery")return DeliveryCheck.Run(Photo());
        if(args.FirstOrDefault()=="letters")return LetterProof.Run();
        if(args.FirstOrDefault() is "draft" or "draft16")
        {
            using var reader=new Analyzer();
            var sample=Library.Read("LabelDesk/assets/Enjoy100.tlabel");
            var scan=reader.Read(args.Length>1?args[1]:Photo(),[],width:75,height:50);
            string Redact(string text)
            {
                foreach(var b in scan.Codes)text=text.Replace(b.Text,"----",StringComparison.OrdinalIgnoreCase);
                return System.Text.RegularExpressions.Regex.Replace(text,@"[A-Za-z0-9]{13,}","***");
            }
            foreach(var line in scan.Lines)
                Console.WriteLine($"{line.Region.X:F2} {line.Region.Y:F2} {line.Region.W:F2} {line.Region.H:F2} {line.Score:F2} {Redact(line.Text)}");
            var draft=Designer.Draft(scan,[sample],false);
            Console.WriteLine(scan.FontEstimate);
            var art=LabelDesk.Printing.Render.Make(draft,scan.Values);
            Console.WriteLine("Layout "+draft.Elements.Count+" "+string.Join(" ",draft.Elements.Where(p=>p.Kind==Kind.Image).Select(p=>p.Name+":"+p.Vector)));
            Directory.CreateDirectory(".work/verify/draft");
            File.WriteAllBytes(".work/verify/draft/initial.png",art.Png());
            Console.WriteLine("Problems "+string.Join(" / ",art.Errors));
            Library.CheckSource(draft,scan);
            Library.Export(draft,".work/verify/draft/initial.tlabel");
            if(args[0]=="draft16")
            {
                // The shipping template and the generated draft are unchanged.
                // Use a separate in-memory copy for an optical check of this fixture.
                var copy=draft.Copy();
                if(copy.Elements.Any(p=>p.NeedsReview&&p.Kind!=Kind.Triangle))
                    throw new InvalidDataException("Review new draft before measuring a native result");
                foreach(var element in copy.Elements)element.NeedsReview=false;
                copy.Approved=true;
                var dir=Path.GetFullPath(".work/verify/draft");
                Console.WriteLine(LabelDesk.Printing.Btw.Export(new(copy,scan.Values,"TSC TX610",2.6,Path.Combine(dir,"draft.btw"),false),dir));
            }
            return art.Errors.Count;
        }
        if(args.FirstOrDefault()=="bt-seed")
        {
            var t1=Library.Read("LabelDesk/assets/Enjoy100.tlabel");
            var r=new LabelDesk.Printing.RecordWriter16();
            r.Write(args[1],t1,t1.Sample());
            Console.WriteLine("Staged "+r.Items.Count+" native objects");
            return 0;
        }
        if(args.Contains("privacy")||args.Contains("unit16")||args.Contains("example16"))
        {
            var baseline=Library.Read("LabelDesk/assets/Enjoy100.tlabel");
            using var analyzer=new Analyzer();
            var row=analyzer.Read(Photo(),[baseline]);
            if(!row.Ready)throw new Exception("sample not ready");
            if(args.Contains("example16")){
                var date=row.Values["date"];
                var dir=Path.GetFullPath(".work/verify/example16");
                Directory.CreateDirectory(dir);
                var example=baseline.Sample();
                example["date"]=date;
                File.WriteAllBytes(Path.Combine(dir,"independent.png"),LabelDesk.Printing.Render.Make(baseline,example).Png());
                Console.WriteLine(LabelDesk.Printing.Btw.Export(new(baseline,example,"TSC TX610",2.6,Path.Combine(dir,"TEST.btw"),true,date),dir));
                return 0;
            }
            if(args.Contains("unit16")){
                Console.WriteLine(LabelDesk.Printing.Btw.Export(new(baseline,row.Values,"TSC TX610",2.6,".work/verify/unit16.btw",false),".work/verify/unitproof"));
                return 0;
            }
            void Inspect(byte[] bytes,string path)
            {
                foreach(var key in new[]{"imei1","imei2","sn","ean"}){
                    var value=row.Values[key];
                    foreach(var enc in new[]{Encoding.UTF8,Encoding.Unicode,Encoding.BigEndianUnicode}){
                        var id=enc.GetBytes(value);
                        var b64=Convert.ToBase64String(id);
                        if(bytes.AsSpan().IndexOf(id)>=0||bytes.AsSpan().IndexOf(Encoding.ASCII.GetBytes(b64))>=0||
                           bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes(b64))>=0)
                            throw new Exception("Private field in "+path+" "+key);
                    }
                }
                if(bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes(Path.GetFullPath("..")+Path.DirectorySeparatorChar))>=0)
                    throw new Exception("Unexpected project path in "+path);
            }
            void CheckStyles(Stream stream)
            {
                using var z=new ZipArchive(stream);
                foreach(var entry in z.Entries){
                    using var content=entry.Open();
                    using var blob=new MemoryStream();content.CopyTo(blob);
                    Inspect(blob.ToArray(),entry.Name);
                }
            }
            CheckStyles(typeof(LabelDesk.Printing.Btw).Assembly.GetManifestResourceStream("Objects16.ld16")!);
            Console.WriteLine("PASS embedded 2016 object records");
            foreach(var path in args.Skip(1)){
                var bytes=File.ReadAllBytes(path);
                Inspect(bytes,path);
                switch(Path.GetExtension(path).ToLowerInvariant())
                {
                    case ".btw":
                        int index=bytes.AsSpan().LastIndexOf("IEND"u8);
                        if(index<0)throw new InvalidDataException("No native preview");
                        using(var source=new MemoryStream(bytes,(index+10),bytes.Length-index-10))
                        using(var z=new ZLibStream(source,CompressionMode.Decompress))
                        using(var output=new MemoryStream())
                        {
                            z.CopyTo(output);
                            var body=output.ToArray();
                            Inspect(body,path+" data");
                            foreach(var k in new[]{"imei1","imei2","sn","ean"})
                                if(body.AsSpan().IndexOf(Encoding.Unicode.GetBytes(baseline.Sample()[k]))<0)
                                    throw new Exception("Missing synthetic value "+k);
                            if(bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes("TEST 测试占位"))<0)throw new Exception("Missing test flag");
                        }
                        break;
                    case ".png":
                        if(LabelDesk.Printing.Btw.CheckNativeRaster(baseline,baseline.Sample(),path)!=4)
                            throw new Exception("Test image mismatch");
                        break;
                    case ".ld16":CheckStyles(new MemoryStream(bytes));break;
                }
                Console.WriteLine("PASS synthetic-data check "+Path.GetFileName(path));
            }
            return 0;
        }
        if(args.Contains("proof16"))
        {
            using var proofGray=Cv2.ImRead(args[1],ImreadModes.Grayscale);
            int failures=0;
            foreach(var (area,expected) in new[]{
                (new Rect(0,50,960,80),"000000000000018"),(new Rect(0,240,960,75),"TEST000000000001"),
                (new Rect(0,415,960,75),"000000000000026"),(new Rect(980,50,790,145),"2000000000008")})
            {
                using var cut=new Mat(proofGray,area);
                var result=Codecs.Decode(cut);
                Console.WriteLine($"{result?.BarcodeFormat} {result?.Text} {result?.Text==expected}");
                if(result?.Text!=expected)failures++;
            }
            return failures;
        }
        if(args.Contains("gui"))return Gui.Run(Photo(),args.Length>1?args[1]:null);
        if(args.Contains("variants"))return VisionChecks.Run(Photo());
        if(args.Contains("print"))
        {
            var t1=Library.Read("LabelDesk/assets/Enjoy100.tlabel");
            var cfg=new LabelDesk.Printing.PrinterSettings();
            Console.WriteLine(string.Join(" ",LabelDesk.Printing.WindowsPrinter.Queues()));
            using var device=new LabelDesk.Printing.WindowsPrinter(cfg,t1.Width,t1.Height);
            Console.WriteLine(device.Description);
            if(!device.Queue.ToFile)throw new Exception("只允许文件端口测试");
            int id=device.Submit([LabelDesk.Printing.Render.Make(t1,t1.Sample())],".work/verify/sample.prn");
            Console.WriteLine("test job "+id);
            foreach(double delta in new[]{2.2,2.3,2.4,2.5,2.6,2.7,2.8}){
                cfg.ExtraWidth=delta;
                using var d=new LabelDesk.Printing.WindowsPrinter(cfg,75,50);
                var file=".work/verify/ruler"+delta+".prn";
                d.Submit([LabelDesk.Printing.WindowsPrinter.Target(75,50)],file);
                Console.WriteLine(d.Description+" "+System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(file),0,70));
            }
            return 0;
        }
        if(args.Contains("bt"))
        {
            var t1=Library.Read("LabelDesk/assets/Enjoy100.tlabel");
            Console.WriteLine(LabelDesk.Printing.Btw.Export(new(t1,t1.Sample(),"TSC TX610",2.6,".work/verify/test16.btw",true),".work/verify/bt16"));
            return 0;
        }
        if(args.Contains("scan"))
        {
            var lib=new Library(".work/verify/profile");
            using var analyzer=new Analyzer();
            var scan=analyzer.Read(args.Length>1?args[1]:Photo(),lib.Templates);
            Console.WriteLine($"t={scan.MatchedId}, border={scan.BorderFound}, turn={scan.Turns}, count={scan.Codes.Count}");
            foreach(var p in scan.Values)Console.WriteLine($"{p.Key}: "+(p.Key is "imei1" or "imei2" or "sn" or "ean"?p.Value.Length+" chars":p.Value));
            Console.WriteLine(string.Join("; ",scan.Errors));
            if(scan.MatchedId!=null){
                var r=LabelDesk.Printing.Render.Make(lib.Find(scan.MatchedId)!,scan.Values);
                Console.WriteLine("print: "+string.Join("; ",r.Errors));
                File.WriteAllBytes(".work/verify/label.png",r.Png());
            }
            Console.WriteLine(clock.Elapsed);
            return scan.Errors.Count;
        }
        using var image=Cv2.ImDecode(File.ReadAllBytes(Photo()),ImreadModes.Color);
        using var ocr=new Ocr();
        Console.WriteLine($"Loaded in {clock.Elapsed}");
        using var gray=image.CvtColor(ColorConversionCodes.BGR2GRAY);
        var raw=Codecs.Locate(gray);
        foreach(var r in raw) Console.WriteLine($"{r.Type} {r.Text.Length} {r.Region}");
        var corners=Geometry.Find(gray,raw,1.5,out bool ok);
        Console.WriteLine(ok+" "+string.Join(",",Geometry.Points(corners,image)));
        using var roi=Geometry.Rectify(image,corners,75,50);
        roi.SaveImage(".work/verify/aligned.png");
        using var ga=roi.CvtColor(ColorConversionCodes.BGR2GRAY);
        foreach(var r in Codecs.Locate(ga)) Console.WriteLine($"rect {r.Type} {r.Text.Length} {r.Region}");
        var t=Reference.Make(roi);
        Library.Export(t,"LabelDesk/assets/Enjoy100.tlabel");
        var raster=LabelDesk.Printing.Render.Make(t,t.Sample());
        Console.WriteLine("Raster issues: "+string.Join("; ",raster.Errors));
        File.WriteAllBytes(".work/verify/render.png",raster.Png());
        if(args.Contains("render")){
            using var rawMat=raster.Mat();
            using var cut=new Mat(rawMat,new Rect(947,780,809,312));
            cut.SaveImage(".work/verify/detail.png");
            using var bars=new Mat(rawMat,new Rect(0,0,930,246));
            bars.SaveImage(".work/verify/line.png");
            return raster.Errors.Count;
        }
        var lines=ocr.Read(roi,75,50,default);
        foreach(var l in lines)Console.WriteLine($"{l.Region.X:F1},{l.Region.Y:F1}  {l.Region.W:F1}×{l.Region.H:F1} {l.Score:P1} "+System.Text.RegularExpressions.Regex.Replace(l.Text,@"[A-Za-z0-9]{12,}","***"));
        Console.WriteLine($"Elapsed {clock.Elapsed}");
        return 0;
    }
}


