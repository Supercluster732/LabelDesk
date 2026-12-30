using OpenCvSharp;
using LabelDesk.Printing;
namespace LabelDesk.Vision;

public static class Designer
{
    static bool Inside(Mark b,Mark area)=>b.CX>=area.X&&b.CX<=area.X+area.W&&b.CY>=area.Y&&b.CY<=area.Y+area.H;
    static double Clamp(double x)=>Math.Round(Math.Max(.02,x),2);
    public static Layout Draft(Scan s,IReadOnlyList<Layout> library, bool reuse)
    {
        var match=library.FirstOrDefault(t=>s.MatchedId==t.Id);
        bool sameSize=match!=null&&Math.Abs(match.Width-s.Width)<.05&&Math.Abs(match.Height-s.Height)<.05;
        Layout t=reuse&&sameSize&&Analyzer.Compatible(s,match!)?match!.Copy():new Layout();
        t.Id=Guid.NewGuid().ToString("N");t.Revision=1;t.Width=s.Width;t.Height=s.Height;
        t.Title=s.Values.GetValueOrDefault("name",s.Values.GetValueOrDefault("model","新标签"))+" · "+t.Size;
        t.Approved=false;
        t.Match=s.Values.Where(pair=>Fields.SpecKeys.Contains(pair.Key)&&(!s.Alerts.ContainsKey(pair.Key)||t.Elements.Count==0))
            .ToDictionary();
        t.SnLength=s.Values.GetValueOrDefault("sn","").Length;
        if(t.Elements.Count!=0)
        {
            foreach(var p in t.Elements)
            {
                p.NeedsReview=p.Keys().Any(k=>s.Alerts.ContainsKey(k)||!s.Values.ContainsKey(k))||s.Notes.Any(n=>n.StartsWith(p.Name+" "));
                if(p.NeedsReview)p.Locked=false;
            }
            return t;
        }
        t.DarkBackground=s.DarkBackground;
        using var mat=Cv2.ImDecode(s.AnalysisImage.Length>0?s.AnalysisImage:s.Aligned,ImreadModes.Color);
        using Mat gray=mat.CvtColor(ColorConversionCodes.BGR2GRAY);
        using Mat mask=gray.Threshold(0,255,ThresholdTypes.BinaryInv|ThresholdTypes.Otsu);
        var type=new PhotoType(gray,mask,t.Width,t.Height);
        type.Choose(s.Lines);
        s.FontEstimate=type.Notes;
        var bars=s.Codes.OrderBy(b=>b.Region.CY).ToList();
        HashSet<string> bound=[];
        int counter=0;
        foreach(var b in bars)
        {
            var kind=Analyzer.KindOf(b);
            var panel=Analyzer.PanelFor(s,b);
            var r=kind==Kind.Qr?b.Region:type.Bars(b.Region);
            if(panel!=null&&r.H>panel.H*1.1)
                r=new(b.Region.X,panel.Y+.14,b.Region.W,panel.H-.28);
            var key=Analyzer.Slot(s,b);
            bool ambiguous=key==null||bound.Contains(key);
            if(ambiguous)key="code"+(++counter);
            if(key==null)continue;
            bound.Add(key!);
            if(!s.Values.ContainsKey(key!))s.Values[key!]=b.Text;
            s.Regions.TryAdd(key!,r);
            var line=s.Lines.Where(l=>Analyzer.Key(l.Text)==key)
                .OrderByDescending(l=>Fields.Normal(l.Text).EndsWith(b.Text,StringComparison.Ordinal))
                .ThenBy(l=>Math.Abs(l.Region.CY-r.CY)).FirstOrDefault();
            string prefix=key switch{"imei1"=>"IMEI1:","imei2"=>"IMEI2:","sn"=>"S/N:","meid"=>"MEID:","eid"=>"EID:",_=>""};
            if(key=="sn"&&line!=null&&line.Text.TrimStart().StartsWith("SN",StringComparison.OrdinalIgnoreCase))
                prefix="SN:";
            var matrix=Codecs.Encode(kind,b.Text,b.Compact);
            double measured=Math.Round(r.W*Render.Scale/matrix.Width,6);
            int dots=Math.Clamp((int)Math.Round(measured),1,64);
            // Rounding each module independently accumulates several tenths
            // of a millimetre over a long symbol. Fit the observed span when
            // there is enough resolution for distinct narrow bars and gaps.
            double? fitted=kind!=Kind.Qr&&measured is >=3.5 and <=64&&Math.Abs(measured-dots)*matrix.Width>=2?measured:null;
            double pitch=fitted??dots;
            double printed=Render.Mm(matrix.Width*pitch);
            double half=kind==Kind.Qr?printed:r.H;
            double origin=r.CX-printed/2;
            double quietLeft=Render.Mm(Math.Ceiling(pitch*(kind==Kind.Qr?4:kind==Kind.Ean13?11:10)));
            double quietRight=kind==Kind.Ean13?Render.Mm(Math.Ceiling(pitch*7)):quietLeft;
            if(t.Width>=printed+quietLeft+quietRight)
                origin=Math.Clamp(origin,quietLeft,t.Width-printed-quietRight);
            var item=new Element{Kind=kind,Name=Fields.Label(key!),Content="{"+key+"}",X=Clamp(origin),Y=Clamp(r.Y),
                W=Clamp(Math.Max(printed,r.W)+.1),H=Clamp(half),Dots=dots,RasterModuleDots=fitted,Compact128=b.Compact,Prefix=prefix,Font=type.Latin,
                NeedsReview=ambiguous||s.Alerts.ContainsKey(key!)||kind!=Kind.Qr&&type.LatinUncertain,TextMm=1.76,
                Caption=kind!=Kind.Qr&&(line!=null||kind==Kind.Ean13||s.Lines.Any(l=>l.Text.Contains(b.Text)))};
            if(panel!=null)
                item.Panel=new(Math.Max(0,item.X-panel.X),Math.Clamp(item.Y-panel.Y,0,1.8),
                    Math.Max(0,panel.X+panel.W-item.X-printed),Math.Max(0,panel.Y+panel.H-item.Y-item.H));
            if(kind==Kind.Ean13)EanMeasure.Fit(gray,t.Width,t.Height,r,b.Text,item);
            if(kind==Kind.Code128&&line!=null&&
                (line.Region.CY<r.Y+r.H-.18||line.Region.CY>r.Y+r.H+3.2||line.Region.X>r.X+r.W))
            {
                // A caption above or beside the symbol is an editable text
                // object bound to the same field, not a second copy below it.
                item.Caption=false;
                var region=type.Ink(line.Region);
                var text=new Element{Name=item.Name+" 明文",Content=prefix+item.Content,Kind=Kind.Text,Font=type.Latin,
                    NeedsReview=item.NeedsReview,TextMm=PhotoType.Em(prefix+b.Text,type.Latin,region),
                    X=Clamp(region.X),Y=Clamp(region.Y),W=Clamp(region.W+.2),H=Clamp(region.H+.24)};
                type.FitLine(text,prefix+b.Text,region);
                if(line.Region.CY<r.Y&&!ambiguous&&!s.Alerts.ContainsKey(key!)&&line.Score>=.90&&
                    Fields.Normal(line.Text).EndsWith(Fields.Normal(b.Text),StringComparison.Ordinal))
                {
                    text.RasterCaptionInsetMm=CaptionMeasure.Inset(gray,t.Width,t.Height,r,text,prefix+b.Text,item.X);
                    if(text.RasterCaptionInsetMm==null)text.NeedsReview=true;
                }
                t.Elements.Add(text);
            }
            else if(kind==Kind.Code128&&line!=null)
            {
                var ink=type.Ink(line.Region);
                item.TextMm=Math.Clamp(PhotoType.Em(prefix+b.Text,item.Font,ink),.8,5);
                item.CaptionX=Math.Round(Math.Clamp(ink.X-item.X,-2,4),3);
                item.CaptionY=Math.Round(Math.Clamp(ink.CY-item.TextMm/2-(item.Y+item.H+.12),-.1,1.5),3);
                type.FitLine(item,prefix+b.Text,ink);
                if(!ambiguous&&!s.Alerts.ContainsKey(key!))
                {
                    if(line.Score>=.90 && Fields.Normal(line.Text).EndsWith(Fields.Normal(b.Text),StringComparison.Ordinal))
                        item.RasterCaptionInsetMm=CaptionMeasure.Inset(gray,t.Width,t.Height,r,item,prefix+b.Text);
                    if(item.RasterCaptionInsetMm==null)item.NeedsReview=true;
                }
            }
            t.Elements.Add(item);
        }
        List<Mark> triangles=[];
        List<Mark> excluded=t.Elements.Where(p=>p.Barcode).Select(p=>new Mark(p.X-(p.Kind==Kind.Ean13?4:.3),p.Y-.3,p.W+(p.Kind==Kind.Ean13?5:1),p.H+(p.Kind==Kind.Qr||!p.Caption?.4:p.TextMm+.48+p.CaptionY))).ToList();
        foreach(var symbol in t.Elements.Where(e=>e.Kind==Kind.Ean13))
        {
            var panel=s.Panels.FirstOrDefault(p=>Inside(Mark.Of(symbol),p));
            if(panel!=null)excluded.Add(panel);
        }
        var known=library.SelectMany(l=>l.Elements).Where(e=>e.Kind==Kind.Image&&e.Fingerprint!=null).ToList();
        Cv2.FindContours(mask,out Point[][] cc,out _,RetrievalModes.External,ContourApproximationModes.ApproxSimple);
        var icons=new List<Mark>();
        var lines=s.Lines.ToList();
        foreach(var icon in Masks.LocateSymbols(mask,mat,t.Width,t.Height))
        {
            if(excluded.Any(q=>Inside(Mark.Of(icon),q)))continue;
            icons.Add(Mark.Of(icon));t.Elements.Add(icon);
        }
        foreach(var c in cc.OrderByDescending(a=>Cv2.ContourArea(a)).Take(60))
        {
            var z=Cv2.BoundingRect(c);
            var mark=new Mark(z.X*t.Width/mat.Width,z.Y*t.Height/mat.Height,z.Width*t.Width/mat.Width,z.Height*t.Height/mat.Height);
            if(mark.H<3.5||mark.W<3.3||mark.W>t.Width*.45||mark.H>t.Height*.5||mark.W/mark.H is >3 or <.35||
                excluded.Any(b=>Inside(mark,b))||icons.Any(b=>Inside(mark,b)))continue;
            var poly=Cv2.ApproxPolyDP(c,.04*Cv2.ArcLength(c,true),true);
            if(poly.Length==3&&s.Lines.Any(l=>Inside(l.Region,mark)&&Analyzer.Key(l.Text)=="date"))
            {
                t.Elements.Add(new(){Name="合格三角",Kind=Kind.Triangle,X=Clamp(mark.X),Y=Clamp(mark.Y),W=Clamp(mark.W),H=Clamp(mark.H),Stroke=.27,NeedsReview=true});
                triangles.Add(mark);
                var certificate=type.Certificate(mark);
                if(certificate.Count==2)
                {
                    lines.RemoveAll(l=>Inside(l.Region,mark)&&l.Region.CY<mark.Y+mark.H*.68);
                    lines.AddRange(certificate);
                }
                continue;
            }
            if(s.Codes.Any(b=>Inside(b.Region,mark))||s.Lines.Any(l=>Inside(l.Region,mark)&&Analyzer.Key(l.Text)!=null))continue;
            var area=Geometry.Pixels(mark.Expand(.24,.24),mat,t.Width,t.Height);
            var fingerprint=Masks.Fingerprint(mat,area);
            var best=known.OrderBy(a=>Masks.Difference(fingerprint,a.Fingerprint)).FirstOrDefault();
            bool same=best!=null&&Masks.Difference(fingerprint,best.Fingerprint)<.09;
            t.Elements.Add(new(){Name=same?best!.Name:"图标 "+(icons.Count+1),Kind=Kind.Image,X=Clamp(mark.X),Y=Clamp(mark.Y),
                W=Clamp(mark.W),H=Clamp(mark.H),Mask=same?best!.Mask:Masks.Extract(mat,area),Vector=same?best!.Vector:null,Fingerprint=fingerprint,NeedsReview=!same});
            icons.Add(mark);
        }
        List<(Element row,Mark ink,string text,double score)> weak=[];
        foreach(var detected in lines.OrderBy(l=>l.Region.CY))
        {
            if(excluded.Any(a=>Inside(detected.Region,a))||icons.Any(a=>Inside(detected.Region,a)))continue;
            foreach(var line in type.Separate(detected))
            {
                var k=Analyzer.Key(line.Text);
                var frameArea=triangles.FirstOrDefault(m=>Inside(line.Region,m));
                bool stamp=frameArea!=null&&(line.Text is "合" or "格"||k=="date");
                Mark r=stamp?line.Region:type.Ink(line.Region);
                if(k!=null&&bound.Contains(k))continue;
                string content=line.Text;
                string name=content.Length>12?content[..12]+"…":content;
                bool flagged=line.Review||line.Score<.93||type.Uncertain(line.Text);
                if(k!=null)
                {
                    name=Fields.Label(k);
                    // Spacing can be recovered from ink even if the OCR flattened it.
                    // Only accept the same characters already observed in this photo.
                    if(k is "name" or "standard" or "capacity"&&s.Values.TryGetValue(k,out var original))
                    {
                        var formatted=Regex.Replace(line.Text,@"^(?:执行标准|机身内存)[:：]?\s*","");
                        if(Fields.Normal(formatted)==Fields.Normal(original)&&formatted.Count(c=>c==' ')>original.Count(c=>c==' '))
                        {s.Values[k]=formatted;if(t.Match.ContainsKey(k))t.Match[k]=formatted;}
                    }
                    content=(k switch{"model"=>line.Text.StartsWith("Model",StringComparison.OrdinalIgnoreCase)?line.Text[..(line.Text.IndexOf(':')+1)]+(line.Text.Contains(": ")?" ":""):"型号: ","color"=>"颜色:",
                          "capacity"=>line.Text.StartsWith("机身内存")?"机身内存:":"","processor"=>"处理器:","cmiit"=>"CMIIT ID:","standard"=>"执行标准:",
                          "imei1"=>"IMEI1:","imei2"=>"IMEI2:","sn"=>"S/N:",_=>""})+"{"+k+"}";
                    bound.Add(k);
                    flagged|=s.Alerts.ContainsKey(k);
                }
                else if(Regex.IsMatch(line.Text,@"(?=[A-Za-z0-9]{12,})[A-Za-z0-9]*[0-9]") || bars.Any(b=>line.Text.Contains(b.Text)))
                {
                    k="field"+(++counter);name="待识别字段 "+counter;content="{"+k+"}";s.Values[k]=line.Text;s.Regions[k]=r;flagged=true;
                }
                bool frame=k=="demo";
                var e=new Element{Kind=Kind.Text,Name=name,Content=content,Font=type.Face(line.Text),
                    Frame=frame,Center=frame,NeedsReview=flagged,Stroke=.14};
                var ink=frame?type.Ink(new Mark(r.X+.28,r.Y+.28,r.W-.56,r.H-.56),false):r;
                type.FitPunctuation(e,s.Values,ink);
                var visible=e.Resolve(s.Values);
                e.TextMm=Math.Clamp(PhotoType.Em(visible,e.Font,ink),.6,7);
                if(stamp&&frameArea is {} triangle)
                {
                    // Keep each character away from the sloped sides. The
                    // date and both vertical glyphs remain separate objects.
                    bool date=k=="date";
                    double band=date?.705:.225;
                    e.W=Clamp(triangle.W*band);
                    e.X=Clamp(triangle.CX-e.W/2);
                    e.H=Clamp(triangle.H*(date?.216:.215));
                    double centre=date?Math.Clamp(ink.CY,triangle.Y+triangle.H*.802,triangle.Y+triangle.H*.862):ink.CY;
                    e.Y=Clamp(centre-e.H/2);
                    e.TextMm=Math.Min(e.H,e.TextMm);
                    double actual=Render.TextWidth(visible,e);
                    if(actual>e.W)e.TextMm*=e.W/actual;
                    e.Center=true;
                    t.Elements.Add(e);
                    continue;
                }
                e.H=frame?Clamp(r.H):Clamp(Math.Max(r.H+.23,e.TextMm*1.08));
                e.Y=Clamp(r.CY-e.H*.5);
                e.X=Clamp(r.X);
                e.W=frame?Clamp(r.W):Clamp(Math.Min(t.Width-r.X,Math.Max(r.W+.15,Render.TextWidth(visible,e)+.10)));
                double quality=type.FitLine(e,visible,ink);
                if(type.TryFieldPair(e,visible,ink,out var label,out var body))
                {
                    t.Elements.Add(label);
                    t.Elements.Add(body);
                }
                else
                {
                    t.Elements.Add(e);
                    if(quality<.80&&!e.Frame&&visible.Length>=3)weak.Add((e,ink,visible,quality));
                }
            }
        }
        // Scratches can extend a short line in both dimensions. Try the
        // local column's measured type size only as a second hypothesis.
        // A heading keeps its own size unless the photo supports the change.
        foreach(var (row,ink,text,score) in weak)
        {
            var peers=t.Elements.Where(p=>p!=row&&p.Kind==Kind.Text&&!p.Frame&&Math.Abs(row.X-p.X)<1.2&&
                Math.Abs(p.Y-row.Y)<13&&p.W>3).Select(p=>p.TextMm).Order().ToArray();
            if(peers.Length<3)continue;
            double median=peers[peers.Length/2];
            if(row.TextMm<1.16*median||peers.Count(v=>Math.Abs(v/median-1)<.07)<peers.Length*.65)continue;
            var trial=row.Copy();trial.TextMm=median;
            double candidate=type.FitLine(trial,text,ink);
            if(candidate<.66||candidate<=score+.02)continue;
            trial.NeedsReview=true;t.Elements[t.Elements.IndexOf(row)]=trial;
        }
        if(t.Elements.Count==0)throw new InvalidDataException("未识别到对象，请调整四角或更换更清晰的照片。");
        return t;
    }
}
