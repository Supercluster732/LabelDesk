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
        Layout t=reuse&&sameSize?match!.Copy():new Layout();
        t.Id=Guid.NewGuid().ToString("N");t.Revision=1;t.Width=s.Width;t.Height=s.Height;
        t.Title=s.Values.GetValueOrDefault("name",s.Values.GetValueOrDefault("model","新标签"))+" · "+t.Size;
        t.Approved=false;
        t.Match=s.Values.Where(pair=>Fields.SpecKeys.Contains(pair.Key)&&!s.Alerts.ContainsKey(pair.Key))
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
        using var mat=Cv2.ImDecode(s.Aligned,ImreadModes.Color);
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
            var r=kind==Kind.Qr?b.Region:type.Bars(b.Region);
            var key=Analyzer.Slot(s,b);
            bool ambiguous=key==null||bound.Contains(key);
            if(ambiguous)key="code"+(++counter);
            if(key==null)continue;
            bound.Add(key!);
            if(!s.Values.ContainsKey(key!))s.Values[key!]=b.Text;
            s.Regions.TryAdd(key!,r);
            var line=s.Lines.FirstOrDefault(l=>Analyzer.Key(l.Text)==key);
            string prefix=key switch{"imei1"=>"IMEI1:","imei2"=>"IMEI2:","sn"=>"S/N:","meid"=>"MEID:",_=>""};
            var matrix=Codecs.Encode(kind,b.Text);
            int dots=Math.Clamp((int)Math.Round(r.W*Render.Scale/matrix.Width),1,64);
            double printed=Render.Mm(matrix.Width*dots);
            double half=kind==Kind.Qr?printed:r.H;
            double origin=r.CX-printed/2;
            var item=new Element{Kind=kind,Name=Fields.Label(key!),Content="{"+key+"}",X=Clamp(origin),Y=Clamp(r.Y),
                W=Clamp(Math.Max(printed,r.W)+.1),H=Clamp(half),Dots=dots,Prefix=prefix,Font=type.Latin,
                NeedsReview=ambiguous||s.Alerts.ContainsKey(key!)||kind!=Kind.Qr&&type.LatinUncertain,TextMm=1.76,
                Caption=kind!=Kind.Qr&&(line!=null||kind==Kind.Ean13||s.Lines.Any(l=>l.Text.Contains(b.Text)))};
            if(kind==Kind.Code128&&line!=null)
            {
                var ink=type.Ink(line.Region);
                item.TextMm=Math.Clamp(PhotoType.Em(prefix+b.Text,item.Font,ink),.8,5);
                item.CaptionX=Math.Round(Math.Clamp(ink.X-item.X,-2,4),3);
                item.CaptionY=Math.Round(Math.Clamp(ink.CY-item.TextMm/2-(item.Y+item.H+.12),-.1,1.5),3);
                type.FitLine(item,prefix+b.Text,ink);
            }
            t.Elements.Add(item);
        }
        List<Mark> excluded=t.Elements.Select(p=>new Mark(p.X-(p.Kind==Kind.Ean13?4:.3),p.Y-.3,p.W+(p.Kind==Kind.Ean13?5:1),p.H+(p.Kind==Kind.Qr?.4:2.95))).ToList();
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
        foreach(var detected in lines.OrderBy(l=>l.Region.CY))
        {
            if(excluded.Any(a=>Inside(detected.Region,a))||icons.Any(a=>Inside(detected.Region,a)))continue;
            foreach(var line in type.Separate(detected))
            {
                Mark r=type.Ink(line.Region);
                var k=Analyzer.Key(line.Text);
                if(k!=null&&bound.Contains(k))continue;
                string content=line.Text;
                string name=content.Length>12?content[..12]+"…":content;
                bool flagged=line.Score<.93||type.Uncertain(line.Text);
                if(k!=null)
                {
                    name=Fields.Label(k);
                    // Spacing can be recovered from ink even if the OCR flattened it.
                    // Only accept the same characters already observed in this photo.
                    if(k is "name" or "standard"&&s.Values.TryGetValue(k,out var original))
                    {
                        var formatted=k=="standard"?Regex.Replace(line.Text,@"^执行标准[:：]?\s*",""):line.Text;
                        if(Fields.Normal(formatted)==Fields.Normal(original)&&formatted.Count(c=>c==' ')>original.Count(c=>c==' '))
                        {s.Values[k]=formatted;if(t.Match.ContainsKey(k))t.Match[k]=formatted;}
                    }
                    content=(k switch{"model"=>"型号: ","color"=>"颜色:","cmiit"=>"CMIIT ID:","standard"=>"执行标准:",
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
                var visible=e.Resolve(s.Values);
                var ink=frame?type.Ink(new Mark(r.X+.28,r.Y+.28,r.W-.56,r.H-.56),false):r;
                e.TextMm=Math.Clamp(PhotoType.Em(visible,e.Font,ink),.6,7);
                e.H=frame?Clamp(r.H):Clamp(Math.Max(r.H+.23,e.TextMm*1.08));
                e.Y=Clamp(r.CY-e.H*.5);
                e.X=Clamp(r.X);
                e.W=frame?Clamp(r.W):Clamp(Math.Min(t.Width-r.X,Math.Max(r.W+.15,Render.TextWidth(visible,e)+.10)));
                type.FitLine(e,visible,ink);
                if(type.TryFieldPair(e,visible,ink,out var label,out var body))
                {
                    t.Elements.Add(label);
                    t.Elements.Add(body);
                }
                else t.Elements.Add(e);
            }
        }
        if(t.Elements.Count==0)throw new InvalidDataException("未识别到对象，请调整四角或更换更清晰的照片。");
        return t;
    }
}
