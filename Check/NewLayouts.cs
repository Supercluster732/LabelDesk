using System.IO;
using LabelDesk;
using LabelDesk.Printing;
using LabelDesk.Vision;
using OpenCvSharp;
using SkiaSharp;
using ZXing;

internal static class NewLayouts
{
    // Independent page composition. Do not use Layout, Designer, or the
    // production renderer to create the truth images or feed expected boxes.
    const string Dir=".work/verify/layouts";
    const int Density=20;
    sealed record Symbol(string Key,string Value,string Title,Mark Body,Mark? Ink,bool Compact);
    sealed record Page(string Tag,int W,int H,string Face,bool Crop=false,bool Dark=false)
    {
        public List<Symbol> Codes=[];
        public HashSet<string> Positive=[];
        public List<(string Text,Mark Ink)> Words=[];
        public List<Mark> Icons=[];
    }
    static Page Make(int n)
    {
        var page=n switch {
            0=>new Page("stack",64,42,"Microsoft YaHei"),
            1=>new Page("columns",94,36,"Arial"),
            2=>new Page("above",52,70,"Segoe UI"),
            3=>new Page("compact",68,40,"Arial",true),
            4=>new Page("split",87,49,"Microsoft YaHei"),
            5=>new Page("side",86,36,"Segoe UI"),
            6=>new Page("reverse",76,44,"Arial",true,true),
            7=>new Page("mixed",84,47,"Microsoft YaHei",false,true),
            _=>throw new ArgumentOutOfRangeException(nameof(n))
        };
        using var sheet=new SKBitmap(page.W*Density,page.H*Density,SKColorType.Bgra8888,SKAlphaType.Opaque);
        using var canvas=new SKCanvas(sheet);
        using var face=SKTypeface.FromFamilyName(page.Face);
        using var black=new SKPaint{Color=SKColors.Black,IsAntialias=true};
        using var solid=new SKPaint{Color=SKColors.Black,IsAntialias=false};
        canvas.Clear(SKColors.White);
        Mark Text(string value,double x,double y,double em=2.1,bool record=true)
        {
            using var font=new SKFont(face,(float)(Density*em)){Subpixel=true,Hinting=SKFontHinting.None,LinearMetrics=true};
            font.MeasureText(value,out var bounds,black);
            canvas.DrawText(value,(float)(x*Density)-bounds.Left,(float)(y*Density)-bounds.Top,SKTextAlign.Left,font,black);
            var ink=new Mark(x,y,bounds.Width/Density,bounds.Height/Density);
            if(record)page.Words.Add((value,ink));
            return ink;
        }
        void Code(string key,double x,double y,int placement=1,string? title=null,
            double module=.169,double height=5,double offset=.2,double em=1.85,bool compact=false)
        {
            string value=key=="qr"?"TEST-QRCODE-100":Fields.Sample()[key];
            title??=key switch{"imei1"=>"IMEI1:","imei2"=>"IMEI2:","sn"=>"S/N:","meid"=>"MEID:","eid"=>"EID:",_=>""};
            bool qr=key=="qr",ean=key=="ean";
            var hints=new Dictionary<EncodeHintType,object>{{EncodeHintType.MARGIN,0}};
            if(!qr&&!ean&&!compact)hints[EncodeHintType.FORCE_CODE_SET]="B";
            var bits=new MultiFormatWriter().encode(value,qr?BarcodeFormat.QR_CODE:ean?BarcodeFormat.EAN_13:BarcodeFormat.CODE_128,1,1,hints);
            if(qr)height=bits.Height*module;
            for(int j=0;j<bits.Height;j++)
            for(int i=0;i<bits.Width;i++)
                if(bits[i,j])canvas.DrawRect((float)((x+i*module)*Density),(float)((y+j*height/bits.Height)*Density),
                    (float)(module*Density),(float)(height/bits.Height*Density),solid);
            Mark body=new(x,y,module*bits.Width,height);
            Mark? ink=placement switch{
                1=>Text(title+value,x+offset,y+height+.45,em,false),
                -1=>Text(title+value,x+offset,y-2.25,em,false),
                2=>Text(title+value,x+body.W+3,y+1.4,em,false),
                _=>null};
            page.Codes.Add(new(key,value,title,body,ink,compact));
        }
        void Icon(double x,double y,double size)
        {
            var rect=SKRect.Create((float)x*Density,(float)y*Density,(float)size*Density,(float)size*Density);
            using var pen=new SKPaint{Style=SKPaintStyle.Stroke,StrokeWidth=5,IsAntialias=true,Color=SKColors.Black};
            canvas.DrawOval(rect,pen);
            canvas.DrawLine(rect.MidX,rect.Top+15,rect.MidX,rect.Bottom-15,pen);
            canvas.DrawLine(rect.Left+15,rect.MidY,rect.Right-15,rect.MidY,pen);
            page.Icons.Add(new(x,y,size,size));
        }
        switch(n)
        {
            case 0:
                Text("型号:AX-20",4,2);Text("颜色:白色",43,2);
                Code("sn",4,7); Code("imei2",4,17);Code("imei1",4,27);
                Text("256GB",45,9);Text("2026.11",43,17);Icon(47,25,7);Text("中国制造",4,37);
                break;
            case 1:
                Text("Model: TEST-A1",4,2.2,2.45);Text("512GB",52,2.2);
                Code("imei2",4,8);Code("imei1",50,8);
                Code("sn",50,19,title:"SN:",offset:.55);Code("meid",4,19);
                Text("For evaluation only",4,30);Text("2026.12",50,30);
                break;
            case 2:
                Text("Model: T100",6,3,2.5);
                Code("imei1",5,12,-1);Code("sn",5,24,-1);Code("imei2",5,36,-1);
                Text("128GB",5,48);Text("2027.01",5,54);Icon(31,50,8);Text("TEST LABEL",5,62);
                break;
            case 3:
                Text("Model: SAMPLE-B",4,2);
                Code("imei1",4,8,module:.212,compact:true);
                Code("imei2",4,18,module:.212,compact:true);
                Code("sn",4,28,title:"S/N:",module:.169,compact:true);
                Code("qr",47,10,0,module:.42);Text("64GB",47,26);Text("2026.10",47,31);
                break;
            case 4:
                Code("sn",43,5,title:"SN:",offset:.4);
                Code("imei1",43,16);Code("imei2",43,27);
                Text("型号:Z-50",4,4,2.45);Text("颜色:黑色",4,10);Text("512GB",4,16);
                Text("中国制造",4,22);Text("2026.08",4,28);Icon(4,35,8);
                Code("qr",22,34,0,module:.4);
                break;
            case 5:
                Text("Model: TEST-M",4,2,2.4);Text("128GB",52,2);
                Code("imei2",5,8,2);Code("sn",5,17,2);Code("imei1",5,26,2);
                break;
            case 6:
                Code("imei2",5,4);Code("sn",5,14);Code("imei1",5,24);
                Text("Model: NEG-081",44,5);Text("512GB",45,17);Text("2027.02",45,27);
                break;
            case 7:
                Code("sn",5,6);Code("imei2",44,6);Code("imei1",5,17);
                Code("eid",5,31,-1);
                Text("型号:KX-87",45,17,2.4);Text("128GB",45,22);Text("2026.10",5,39);
                page.Positive.UnionWith(["sn","imei2","eid"]);
                break;
        }
        canvas.Flush();
        using var src=Mat.FromPixelData(sheet.Height,sheet.Width,MatType.CV_8UC4,sheet.GetPixels(),sheet.RowBytes);
        using var gray=src.CvtColor(ColorConversionCodes.BGRA2GRAY);
        if(page.Dark)
        {
            Cv2.BitwiseNot(gray,gray);
            foreach(var c in page.Codes.Where(c=>page.Positive.Contains(c.Key)))
            {
                using var strip=new Mat(gray,Geometry.Pixels(c.Body.Expand(1.95,.14),gray,page.W,page.H));
                Cv2.BitwiseNot(strip,strip);
            }
        }
        using var scene=new Mat();
        int border=page.Crop?0:69;
        Cv2.CopyMakeBorder(gray,scene,border,border,border,border,BorderTypes.Constant,Scalar.All(page.Dark?190:76));
        Cv2.GaussianBlur(scene,scene,new Size(5,5),.85);
        scene.ConvertTo(scene,MatType.CV_8UC1,.79,20);
        File.WriteAllBytes(Path.Combine(Dir,page.Tag+".png"),scene.ImEncode(".png"));
        return page;
    }
    static void Inspect(Page page,Analyzer analyzer)
    {
        var path=Path.Combine(Dir,page.Tag);
        var s=analyzer.Read(path+".png",[],width:page.W,height:page.H);
        var t=Designer.Draft(s,[],false);
        var result=Render.Make(t,s.Values);
        Console.WriteLine($"{page.Tag} paper={s.BorderFound} turn={s.Turns} codes={s.Codes.Count}/{page.Codes.Count} errors={string.Join("|",result.Errors)}");
        using var image=result.Mat();
        File.WriteAllBytes(path+"-draft.png",result.Png());
        File.WriteAllBytes(path+"-rect.jpg",s.Aligned);
        var detail=new List<string>();
        foreach(var l in s.Lines)detail.Add($"ocr {l.Score:F2} {l.Region.X:F2},{l.Region.Y:F2} {l.Region.W:F2}x{l.Region.H:F2} {l.Text}");
        foreach(var p in t.Elements)detail.Add($"{p.Kind} {p.X:F2},{p.Y:F2} {p.W:F2}x{p.H:F2} {p.Content} {p.Prefix} {p.TextMm:F2} {p.Font} {p.Caption} {p.RasterCaptionInsetMm} {p.NeedsReview}");
        File.WriteAllLines(path+"-info.txt",detail);
        List<string> failures=[];
        if(t.DarkBackground!=page.Dark)failures.Add("polarity");
        if(!Analyzer.Compatible(s,t))failures.Add("self match");
        if(page.Dark)
        {
            foreach(var p in t.Elements.Where(a=>a.Barcode))
            {
                var panel=p.Panel;
                p.Panel=panel==null?new LightPanel(2,.18,2,.18):null;
                if(Analyzer.Compatible(s,t))failures.Add("reused a different panel polarity");
                p.Panel=panel;
            }
        }
        if(s.Codes.Count!=page.Codes.Count||t.Elements.Count(p=>p.Barcode)!=page.Codes.Count)failures.Add("code count");
        failures.AddRange(result.Errors);
        foreach(var code in page.Codes)
        {
            var hit=t.Elements.FirstOrDefault(e=>e.Barcode&&e.Resolve(s.Values)==code.Value);
            bool bound=hit!=null&&(code.Key=="qr"||hit.Keys().Contains(code.Key));
            if(hit==null){failures.Add("missing "+code.Key);continue;}
            if(!bound)failures.Add("binding "+code.Key);
            if((hit.Panel!=null)!=page.Positive.Contains(code.Key))failures.Add("panel "+code.Key);
            if(Math.Abs(hit.X-code.Body.X)>.28||Math.Abs(hit.Y-code.Body.Y)>.28)failures.Add("position "+code.Key);
            if(hit.Kind==Kind.Code128&&code.Compact!=hit.Compact128)failures.Add("encoding "+code.Key);
            if(code.Ink is {} ink)
            {
                bool below=ink.Y>=code.Body.Y+code.Body.H;
                if(below!=hit.Caption||below&&hit.Prefix!=code.Title||
                    !below&&!t.Elements.Any(e=>e.Kind==Kind.Text&&e.Keys().Contains(code.Key)&&e.Resolve(s.Values)==code.Title+code.Value&&Math.Abs(e.Y+e.H/2-ink.CY)<.6))
                    failures.Add("caption "+code.Key);
            }
            Console.WriteLine($"  {code.Key} bound={bound} dx={hit.X-code.Body.X:F2} dy={hit.Y-code.Body.Y:F2} caption={hit.Caption} prefix={hit.Prefix} review={hit.NeedsReview}");
        }
        static string Normal(string s)=>Fields.Normal(s).Replace(".","").Replace("-","");
        int words=0;
        foreach(var word in page.Words)
        {
            string actual=string.Concat(t.Elements.Where(e=>e.Kind==Kind.Text&&Math.Abs(e.Y+e.H/2-word.Ink.CY)<1.1&&e.X<word.Ink.X+word.Ink.W+.6&&e.X+e.W>word.Ink.X-.6)
                .OrderBy(e=>e.X).Select(e=>e.Resolve(s.Values)));
            if(Normal(actual)==Normal(word.Text))words++;
            else Console.WriteLine($"  word {word.Text} => {actual}");
        }
        Console.WriteLine($"  words {words}/{page.Words.Count} icons {t.Elements.Count(e=>e.Kind==Kind.Image)}/{page.Icons.Count} review {t.Elements.Count(e=>e.NeedsReview)}");
        Library.CheckSource(t,s);
        Library.Export(t,path+".tlabel");
        if(words!=page.Words.Count)failures.Add("text");
        if(t.Elements.Count(e=>e.Kind==Kind.Image)!=page.Icons.Count)failures.Add("icons");
        if(!Render.Make(Library.Read(path+".tlabel"),s.Values).Gray.SequenceEqual(result.Gray))failures.Add("round trip");
        if(failures.Count>0)throw new InvalidDataException(string.Join(", ",failures));
    }
    public static int Run(string[] args)
    {
        Directory.CreateDirectory(Dir);
        using var analyzer=new Analyzer();
        int errors=0;
        foreach(int i in args.Length==0?Enumerable.Range(0,8):args.Select(int.Parse))
        {
            try{Inspect(Make(i),analyzer);}
            catch(Exception ex){Console.WriteLine($"FAIL {i} {ex.Message}");errors++;}
        }
        return errors;
    }
}
