using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LabelDesk;
using LabelDesk.Vision;
using LabelDesk.Printing;

internal static class PhotoSet
{
    // Both real photographs and optional ground truth stay outside source
    // control. Expected values are passed only to Evaluate, after export.
    sealed record Expected(double Width,double Height,bool Dark,Dictionary<string,string> Fields,
        Dictionary<string,string> Codes,string[] Fixed,string[] Order,string[] Above,
        string[] Panels,bool MatrixEan,string[] Vectors,int Triangles);
    static void Evaluate(Expected truth,Layout t,Scan s,List<string> errors)
    {
        if(t.DarkBackground!=truth.Dark)errors.Add("polarity");
        var bars=t.Elements.Where(p=>p.Barcode).ToList();
        var panels=bars.Where(p=>p.Panel!=null).SelectMany(p=>p.Keys()).Order().ToList();
        if(!panels.SequenceEqual(truth.Panels.Order()))errors.Add("light panels");
        if(bars.Count!=truth.Codes.Count||s.Codes.Count!=truth.Codes.Count)errors.Add("symbol count");
        if(!bars.Where(p=>p.Kind==Kind.Code128).OrderBy(p=>p.Y).SelectMany(p=>p.Keys()).SequenceEqual(truth.Order))
            errors.Add("order");
        foreach(var (k,digest) in truth.Codes)
        {
            var hits=bars.Where(p=>p.Keys().Contains(k)).ToList();
            if(hits.Count!=1){errors.Add("binding "+k);continue;}
            var e=hits[0];
            var value=e.Resolve(s.Values);
            if(!Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).Equals(digest,StringComparison.OrdinalIgnoreCase))
                errors.Add("code "+k);
            if(!s.Codes.Any(c=>c.Text==value&&!c.PatternOnly))errors.Add("no independent decode "+k);
            if(e.Kind==Kind.Ean13&&e.MatrixEan!=truth.MatrixEan)errors.Add("EAN digits");
            var separate=t.Elements.Where(p=>p.Kind==Kind.Text&&p.Keys().Contains(k)).ToArray();
            if(truth.Above.Contains(k))
            {
                if(e.Caption||separate.Length!=1||separate[0].Y>=e.Y)errors.Add("upper caption "+k);
            }
            else if(e.Kind!=Kind.Qr&&(!e.Caption||separate.Length!=0))errors.Add("caption "+k);
        }
        foreach(var (k,value) in truth.Fields)
        {
            if(!t.Keys().Contains(k)||s.Values.GetValueOrDefault(k)!=value)errors.Add("field "+k);
            if(Fields.SpecKeys.Contains(k)&&t.Match.GetValueOrDefault(k)!=value)errors.Add("template "+k);
        }
        if(t.Keys().Except(truth.Fields.Keys).Except(truth.Codes.Keys).Any())errors.Add("extra field");
        // Punctuation width and spaces are tested separately against actual ink.
        static string Literal(string text)=>text.Replace(" ","").Replace('：',':').Replace('，',',')
            .Replace('；',';').Replace('（','(').Replace('）',')').Replace('！','!').Replace('？','?');
        string fixedText=Literal(string.Concat(t.Elements.Where(p=>p.Kind==Kind.Text&&!p.Keys().Any(truth.Codes.ContainsKey))
            .Select(p=>Fields.Tokens.Replace(p.Content,""))));
        foreach(var word in truth.Fixed.OrderByDescending(a=>a.Length))
        {
            string text=Literal(word);
            int start=fixedText.IndexOf(text,StringComparison.Ordinal);
            if(start<0)errors.Add("fixed text #"+Array.IndexOf(truth.Fixed,word));
            else fixedText=fixedText.Remove(start,text.Length);
        }
        if(fixedText.Length>0)errors.Add("extra text");
        if(!t.Elements.Where(e=>e.Kind==Kind.Image).Select(e=>e.Vector).Order().SequenceEqual(truth.Vectors.Order()))
            errors.Add("symbols");
        if(t.Elements.Count(e=>e.Kind==Kind.Triangle)!=truth.Triangles)errors.Add("triangle count");
    }

    // Exercise the second import with a full shelf. Only in-memory test copies
    // are marked reviewed. Never promote or edit a user's saved drafts.
    public static int Reuse(string[] paths)
    {
        if(paths.Length<3||paths[0]!="--expected")throw new ArgumentException("photo-reuse --expected <manifest> <photos...>");
        var expected=JsonSerializer.Deserialize<Dictionary<string,Expected>>(File.ReadAllText(paths[1]))
            ??throw new InvalidDataException("invalid ground truth");
        string Dir(string path)=>Path.Combine(".work/verify/photos",Path.GetFileNameWithoutExtension(path));
        var cases=paths[2..].Select(path=>
        {
            var t=Library.Read(Path.Combine(Dir(path),"draft.tlabel"));
            foreach(var p in t.Elements)p.NeedsReview=false;
            t.Approved=true;
            Library.Validate(t);
            return (path,t);
        }).ToList();
        var shelf=cases.Select(c=>c.t).ToArray();
        using var analyzer=new Analyzer();
        int failed=0;
        foreach(var (path,t) in cases)
        {
            var target=expected[Path.GetFileName(path)];
            var scan=analyzer.Read(path,shelf);
            var errors=new List<string>();
            if(scan.MatchedId!=t.Id||scan.MatchedRevision!=t.Revision)errors.Add("shelf match");
            Evaluate(target,t,scan,errors);
            var other=t.Copy();
            other.DarkBackground=!t.DarkBackground;
            if(Analyzer.Compatible(scan,other))errors.Add("opposite polarity accepted");
            if(t.DarkBackground)
            {
                foreach(var code in t.Elements.Where(p=>p.Barcode))
                {
                    other=t.Copy();
                    other.Elements[t.Elements.IndexOf(code)].Panel=code.Panel==null?new LightPanel(2,.2,2,.2):null;
                    if(Analyzer.Compatible(scan,other))errors.Add("different local polarity accepted");
                }
            }
            other=t.Copy();
            var linear=other.Elements.Where(e=>e.Kind==Kind.Code128).ToArray();
            if(linear.Length>=2)
            {
                (linear[0].Content,linear[1].Content)=(linear[1].Content,linear[0].Content);
                if(Analyzer.Compatible(scan,other))errors.Add("swapped fields accepted");
            }
            other.Elements.Remove(other.Elements.First(e=>e.Barcode));
            if(Analyzer.Compatible(scan,other))errors.Add("missing symbol accepted");
            var png=Render.Make(t,scan.Values);
            errors.AddRange(png.Errors);
            using var actual=png.Mat();
            using var original=OpenCvSharp.Cv2.ImDecode(File.ReadAllBytes(Path.Combine(Dir(path),"preview.png")),OpenCvSharp.ImreadModes.Grayscale);
            if(original.Size()!=actual.Size()||OpenCvSharp.Cv2.Norm(actual,original,OpenCvSharp.NormTypes.L1)!=0)
                errors.Add("different raster after matching");
            Library.WriteJson(Path.Combine(Dir(path),"reuse.json"),new {t.Id,Matched=scan.MatchedId==t.Id,Errors=errors,Alerts=scan.Alerts.Keys,Notes=scan.Notes.Count});
            Console.WriteLine($"{Path.GetFileNameWithoutExtension(path)} alerts={scan.Alerts.Count} notes={scan.Notes.Count} {(errors.Count==0?"PASS":"FAIL "+string.Join(" / ",errors))}");
            if(errors.Count>0)failed++;
        }
        return failed;
    }

    public static int Run(string[] paths)
    {
        Dictionary<string,Expected>? expected=null;
        if(paths.Length>=2&&paths[0]=="--expected")
        {
            expected=JsonSerializer.Deserialize<Dictionary<string,Expected>>(File.ReadAllText(paths[1]))
                ??throw new InvalidDataException("invalid ground truth");
            paths=paths[2..];
        }
        using var analyzer=new Analyzer();
        int failed=0;
        foreach(string path in paths)
        {
            string dir=Path.Combine(".work/verify/photos",Path.GetFileNameWithoutExtension(path));
            Directory.CreateDirectory(dir);
            string errorFile=Path.Combine(dir,"error.txt");
            try
            {
                var clock=Stopwatch.StartNew();
                var target=expected?[Path.GetFileName(path)];
                var scan=analyzer.Read(path,[],width:target?.Width??75,height:target?.Height??50);
                double read=clock.Elapsed.TotalSeconds;
                File.WriteAllBytes(Path.Combine(dir,"aligned.jpg"),scan.Aligned);
                if(scan.AnalysisImage.Length>0)File.WriteAllBytes(Path.Combine(dir,"positive.png"),scan.AnalysisImage);
                Library.WriteJson(Path.Combine(dir,"scan.json"),new {scan.Corners,scan.Panels,scan.DarkBackground,scan.Turns,scan.BorderFound,scan.Values,scan.Codes,scan.Lines,scan.Alerts,scan.Notes});
                var t=Designer.Draft(scan,[],false);
                double design=clock.Elapsed.TotalSeconds-read;
                var png=Render.Make(t,scan.Values);
                var errors=png.Errors.ToList();
                Library.WriteJson(Path.Combine(dir,"layout.json"),t);
                Library.CheckSource(t,scan);
                t.FontVersions=Render.FontVersions(t);
                Library.Export(t,Path.Combine(dir,"draft.tlabel"));
                var reloaded=Library.Read(Path.Combine(dir,"draft.tlabel"));
                if(!Render.Make(reloaded,scan.Values).Gray.SequenceEqual(png.Gray))errors.Add("template round trip");
                if(!Analyzer.Compatible(scan,t))errors.Add("geometry matching");
                var example=Render.Make(reloaded,reloaded.Sample());
                errors.AddRange(example.Errors.Select(a=>"placeholder "+a));
                var preview=Path.Combine(dir,"preview.png");
                if(png.Errors.Count==0)PngOutput.Write(reloaded,scan.Values,preview);
                else File.WriteAllBytes(preview,png.Png());
                if(target!=null)Evaluate(target,reloaded,scan,errors);
                Library.WriteJson(Path.Combine(dir,"result.json"),new {scan.Values,scan.FontEstimate,Errors=errors,ReadTime=read,DesignTime=design,Checked=target!=null});
                Console.WriteLine($"{Path.GetFileNameWithoutExtension(path)} border={scan.BorderFound} dark={t.DarkBackground} codes={scan.Codes.Count} read={read:F1}s design={design:F1}s flags={t.Elements.Count(e=>e.NeedsReview)} {(errors.Count==0?"PASS":"FAIL "+string.Join(" / ",errors))}");
                if(errors.Count>0)failed++;
                if(File.Exists(errorFile))File.Delete(errorFile);
            }
            catch(Exception ex){Console.WriteLine($"FAIL {ex.GetType().Name}");File.WriteAllText(errorFile,ex.ToString());failed++;}
        }
        return paths.Length==0?1:failed;
    }
}
