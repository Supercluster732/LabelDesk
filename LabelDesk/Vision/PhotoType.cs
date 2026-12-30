using LabelDesk.Printing;
using OpenCvSharp;
using SkiaSharp;

namespace LabelDesk.Vision;

// Fit physical ink bounds, not the padded text detector rectangles. The family is
// a suggestion from locally installed outlines and never a claim about provenance.
internal sealed class PhotoType(Mat gray,Mat mask,double width,double height)
{
    readonly double sx=gray.Width/width,sy=gray.Height/height;
    static double Mm(double a)=>Math.Round(a,3);
    Rect Pixels(Mark area)=>Geometry.Pixels(area,mask,width,height);
    Mark MarkOf(Rect a)=>new(a.X/sx,a.Y/sy,a.Width/sx,a.Height/sy);
    public string Chinese {get;private set;}="Microsoft YaHei";
    public string Latin {get;private set;}="Segoe UI";
    public bool ChineseUncertain {get;private set;}=true;
    public bool LatinUncertain {get;private set;}=true;
    public string Notes {get;private set;}="";
    static bool Cjk(string s)=>s.Any(IsHan);
    static bool IsHan(char c)=>c is >= '\u3400' and <= '\u9fff';

    public Mark Ink(Mark region,bool expand=true)
    {
        var rect=Pixels(expand?region.Expand(.10,.105):region);
        if(rect.Width<3||rect.Height<3)return region;
        using var patch=new Mat(mask,rect);
        var r=Cv2.BoundingRect(patch);
        if(r.Width<2||r.Height<2)return region;
        if(expand&&rect.Width>rect.Height*2.4&&rect.Height>=10)
        {
            // OCR boxes can overlap a neighbouring code, scratches or ink
            // below the sticker. Isolate the run containing the text body.
            using var rows=new Mat();
            Cv2.Reduce(patch,rows,ReduceDimension.Column,ReduceTypes.Avg,MatType.CV_32F);
            rows.GetArray(out float[] d);
            int h=d.Length,centre=h/2,lo=centre,hi=centre;
            double cutoff=Math.Clamp(d[(h/4)..(3*h/4)].Average()*.14,4,19);
            while(lo>0&&d[lo-1]>=cutoff)lo--;
            while(hi+1<h&&d[hi+1]>=cutoff)hi++;
            if(hi-lo>=h*.28)
            {
                // Keep thin ascenders and descenders but stop at an empty row.
                if(lo>0&&d[lo-1]>1)lo--;
                if(hi+1<h&&d[hi+1]>1)hi++;
                using var strip=new Mat(patch,new Rect(0,lo,patch.Width,hi-lo+1));
                var core=Cv2.BoundingRect(strip);
                if(core.Width>=r.Width*.65&&core.Height>=5)
                    r=new Rect(core.X,lo+core.Y,core.Width,core.Height);
            }
        }
        if(expand&&rect.Width>rect.Height*2.4&&r.Height>=10)
        {
            // Ignore clipped strokes from the previous field and pen marks
            // extending sideways from the baseline.
            using var body=new Mat(patch,new Rect(r.X,r.Y,r.Width,(int)Math.Ceiling(r.Height*.68)));
            using var profile=new Mat();
            Cv2.Reduce(body,profile,ReduceDimension.Row,ReduceTypes.Avg,MatType.CV_32F);
            profile.GetArray(out float[] a);
            int start=Array.FindIndex(a,x=>x>25),end=Array.FindLastIndex(a,x=>x>25);
            if(start>=0&&end-start>r.Width*.52)
            {
                int t=start;
                for(int x=start+1;x<=end;x++)
                {
                    if(a[x]<12)continue;
                    if(x-t>r.Height*.70)
                    {
                        if(t-start<r.Height*.62&&t-start<r.Width*.17)start=x;
                        if(end-x<r.Height*.62&&end-x<r.Width*.17){end=t;break;}
                    }
                    t=x;
                }
                int l=start>r.Height*.18?start:0,u=r.Width-end>r.Height*.18+1?end+1:r.Width;
                if(u-l>=r.Width*.5&&(l>0||u<r.Width))
                {
                    using var narrowed=new Mat(patch,new Rect(r.X+l,r.Y,u-l,r.Height));
                    var fresh=Cv2.BoundingRect(narrowed);
                    r=new(r.X+l+fresh.X,r.Y+fresh.Y,fresh.Width,fresh.Height);
                }
            }
        }
        return MarkOf(new(rect.X+r.X,rect.Y+r.Y,r.Width,r.Height));
    }
    public Mark Bars(Mark detected)
    {
        var a=Pixels(detected.Expand(0,.45));
        if(a.Width<20||a.Height<10)return detected;
        using var crop=new Mat(mask,a);
        using var rows=new Mat();
        Cv2.Reduce(crop,rows,ReduceDimension.Column,ReduceTypes.Avg,MatType.CV_32F);
        rows.GetArray(out float[] density);
        // Walk outward from the bar body. End guards and the number underneath
        // have much less ink than the full symbol.
        int y=density.Length/2, bottom=y;
        double cutoff=density.Order().ElementAt(y)*.32;
        while(y>0&&density[y-1]>cutoff)y--;
        while(bottom+1<density.Length&&density[bottom+1]>cutoff)bottom++;
        if(bottom-y<detected.H*sy*.65)return detected;
        return new(detected.X,(a.Y+y)/sy,detected.W,(bottom-y+1)/sy);
    }
    static SKFont Typeface(string name,float pixels)=>new(Render.Face(name,false),pixels)
        {Subpixel=true,LinearMetrics=true,Hinting=SKFontHinting.None,Edging=SKFontEdging.Antialias};

    // Optical comparison uses the whole glyph silhouette. Account for a small
    // capture blur and the very limited number of pixels in a phone photograph.
    double Similarity(string text,string family,Mark ink)
    {
        var rect=Pixels(ink);
        if(rect.Width<5||rect.Height<6||text.Length is 0 or >100)return 0;
        using var font=Typeface(family,48);
        if(!font.ContainsGlyphs(text))return 0;
        font.MeasureText(text,out var bounds);
        if(bounds.Width<=1||bounds.Height<=1)return 0;
        int w=Math.Max(2,(int)Math.Ceiling(bounds.Width)),h=Math.Max(2,(int)Math.Ceiling(bounds.Height));
        using SKBitmap bitmap=new(w,h,SKColorType.Gray8,SKAlphaType.Opaque);
        using var canvas=new SKCanvas(bitmap);
        using var white=new SKPaint{Color=SKColors.White,IsAntialias=true};
        canvas.Clear(SKColors.Black);
        canvas.DrawText(text,-bounds.Left,-bounds.Top,SKTextAlign.Left,font,white);
        canvas.Flush();
        using var sample=Mat.FromPixelData(h,w,MatType.CV_8UC1,bitmap.GetPixels(),bitmap.RowBytes);
        using var target=new Mat(gray,rect);
        using var blurred=new Mat();
        using var result=new Mat();
        using var whiteInk=new Mat();
        target.ConvertTo(whiteInk,MatType.CV_8UC1,-1,210);
        double best=0;
        for(int adjust=-1;adjust<=1;adjust++)
        {
            using var glyph=sample.Resize(new Size(rect.Width+adjust,rect.Height),0,0,InterpolationFlags.Area);
            Cv2.GaussianBlur(glyph,blurred,new Size(3,3),.72);
            using var padded=new Mat();
            Cv2.CopyMakeBorder(blurred,padded,1,1,2,2,BorderTypes.Constant,Scalar.Black);
            Cv2.MatchTemplate(padded,whiteInk,result,TemplateMatchModes.CCoeffNormed);
            Cv2.MinMaxLoc(result,out _,out double correlation);
            best=Math.Max(best,correlation);
        }
        var ratio=(double)rect.Width/rect.Height*h/w;
        return best-.13*Math.Min(1,Math.Abs(Math.Log(ratio)));
    }
    // Compare the finished line, including resolved fields. Keep the matching
    // data, codes, and punctuation inside URLs and numbers untouched.
    public void FitPunctuation(Element e,Values values,Mark ink)
    {
        if(e.Kind!=Kind.Text||e.Frame||e.Content.Length is <3 or >110)return;
        var rect=Pixels(ink);
        if(rect.Height<8||rect.Width<15)return;
        string content=e.Content;
        const string narrow=":,;!?()",wide="：，；！？（）";
        var candidates=Regex.Matches(content,@" *[:：,，;；!！?？()（）] *");
        if(candidates.Count is 0 or >12)return;
        // A URL may contain Han characters and delimiters in its path/query.
        // The separator before the address still belongs to the field title.
        var addresses=Regex.Matches(content,@"(?:[a-z]+://|www\.|(?:[a-z0-9-]+\.)+[a-z]{2,}(?=[:/?#]))\S+",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        bool InAddress(Match token)=>addresses.Any(a=>a.Index<token.Index+token.Length&&token.Index<a.Index+a.Length);
        // Try both brackets as a pair before scoring individual glyphs.
        foreach(Match pair in Regex.Matches(content,@"[(（]([^()（）]+)[)）]").Reverse())
        {
            if(InAddress(pair))continue;
            if(!Cjk(pair.Value)&&!(pair.Index>0&&IsHan(content[pair.Index-1])))continue;
            string inner=pair.Groups[1].Value;
            double best=Similarity(e.Resolve(values),e.Font,ink);
            foreach(string variant in new[]{"("+inner+")","（"+inner+"）"})
            {
                var trial=content[..pair.Index]+variant+content[(pair.Index+pair.Length)..];
                double score=Similarity(Fields.Tokens.Replace(trial,m=>values.GetValueOrDefault(m.Groups[1].Value,"")),e.Font,ink);
                if(score>.35&&score>best+.018){content=trial;best=score;}
            }
        }
        foreach(Match token in candidates.Reverse())
        {
            if(InAddress(token))continue;
            int index=token.Index;
            string before=content[..index],after=content[(index+token.Length)..];
            char ch=token.Value.Trim()[0];
            int k=Math.Max(narrow.IndexOf(ch),wide.IndexOf(ch));
            bool chinese=before.Length>0&&IsHan(before[^1])||after.Length>0&&IsHan(after[0]);
            if(!chinese&&!(k==0&&before=="CMIIT ID"))continue;
            if(k==0&&(before.Length==0||after.Length==0||after.StartsWith("//")||
                before.Contains("://")||char.IsDigit(before[^1])&&char.IsDigit(after[0])))continue;
            string Resolve(string format)=>Fields.Tokens.Replace(format,m=>values.GetValueOrDefault(m.Groups[1].Value,""));
            var head=Resolve(before);
            var body=Resolve(after);
            if(head.Length+body.Length>96||k==0&&(head.Length==0||body.Length==0))continue;
            var options=new List<string>{token.Value,narrow[k].ToString(),wide[k].ToString()};
            if(k<=4)options.Add(narrow[k]+" ");
            if(k==0)options.AddRange([":  "," :"," : "]);
            var gap=k==0?ColonGap(rect,head,body,e.Font):null;
            double Score(string sep)
            {
                string line=head+sep+body;
                double score=Similarity(line,e.Font,ink);
                if(gap==null||score<=0)return score;
                // A long line can have the right length even when the body
                // starts too early. Also compare the two adjacent blank runs.
                using var font=Typeface(e.Font,100);
                font.MeasureText(line,out var bounds);
                float prefix=font.MeasureText(head,out var l);
                float space=font.MeasureText(sep,out var dots);
                font.MeasureText(body,out var r);
                double scale=rect.Width/bounds.Width;
                double left=(prefix+dots.Left-l.Right)*scale,right=(space+r.Left-dots.Right)*scale;
                double error=Math.Abs(gap.Value.left-left)+Math.Abs(gap.Value.right-right);
                return .4*score+.6*(1-Math.Min(1,error/(rect.Height*.55)));
            }
            var best=token.Value;
            double baseline=Score(best),maximum=baseline;
            foreach(string option in options.Distinct().Skip(1))
            {
                var score=Score(option);
                if(score>maximum){best=option;maximum=score;}
            }
            if(maximum>=.35&&maximum>baseline+.018)
                content=before+best+after;
        }
        e.Content=content;
    }
    // A colon has two separated dots in a narrow column. Require both
    // strokes, and use the font only to restrict the search to the title end.
    (int left,int right,int split)? ColonGap(Rect rect,string head,string body,string family)
    {
        using var f=Typeface(family,100);
        f.MeasureText(head+": "+body,out var line);
        if(line.Width<=0)return null;
        double aim=(f.MeasureText(head)-line.Left+f.MeasureText(":")*.5)*rect.Width/line.Width;
        using var roi=new Mat(mask,rect);
        using var profile=new Mat();
        Cv2.Reduce(roi,profile,ReduceDimension.Row,ReduceTypes.Max,MatType.CV_8U);
        profile.GetArray(out byte[] cols);
        int h=rect.Height;
        for(int x=1;x<cols.Length-1;x++)
        {
            if(cols[x]==0||cols[x-1]!=0||Math.Abs(x-aim)>.52*h)continue;
            int end=x+1;
            while(end<cols.Length&&cols[end]>0)end++;
            if(end-x>Math.Max(2,h*.23))continue;
            using var glyph=new Mat(roi,new Rect(x,0,end-x,h));
            using var rows=new Mat();
            Cv2.Reduce(glyph,rows,ReduceDimension.Column,ReduceTypes.Max,MatType.CV_8U);
            rows.GetArray(out byte[] scan);
            var bands=Enumerable.Range(0,h).Where(i=>scan[i]!=0&&(i==0||scan[i-1]==0)).ToArray();
            if(bands.Length!=2||bands[1]-bands[0]<.23*h||scan.Count(v=>v!=0)>h*.54)continue;
            int prev=x-1,next=end;
            while(prev>=0&&cols[prev]==0)prev--;
            while(next<cols.Length&&cols[next]==0)next++;
            if(prev>=0&&next<cols.Length)return (x-prev-1,next-end,(next+end)/2);
        }
        return null;
    }
    public void Choose(IReadOnlyList<TextLine> lines)
    {
        string[] cn=["HarmonyOS Sans SC","Microsoft YaHei","SimHei","DengXian","Noto Sans SC","SimSun"];
        string[] en=["HarmonyOS Sans SC","Segoe UI","Arial","Microsoft YaHei","Calibri","Verdana","DengXian"];
        (string name,bool uncertain,double score) Rank(bool chinese,string[] faces,string fallback)
        {
            var examples=lines.Where(l=>l.Score>=.90&&l.Text.Length is >=3 and <=28&&l.Region.H>=1&&
                l.Region.H<=4&&l.Region.W>l.Region.H*2&&Cjk(l.Text)==chinese&&
                (chinese?Regex.IsMatch(l.Text,@"^[一-鿿0-9]+$"):Regex.IsMatch(l.Text,@"^[A-Za-z0-9./:-]+$")))
                .OrderByDescending(l=>l.Score).Take(10).Select(l=>(l.Text,Ink(l.Region))).ToArray();
            if(examples.Length==0)return (fallback,true,0);
            var scores=new List<(string family,double score)>();
            foreach(var family in faces)
            {
                try
                {
                    var values=examples.Select(e=>Similarity(e.Text,family,e.Item2)).OrderDescending().ToList();
                    scores.Add((family,values.Take(Math.Max(1,(int)Math.Ceiling(values.Count*.75))).Average()));
                }
                catch(InvalidDataException){} // This family is absent on the current workstation.
            }
            var ranked=scores.OrderByDescending(v=>v.score).ToList();
            if(ranked.Count==0)return (fallback,true,0);
            var top=ranked[0];
            return (top.family,examples.Length<2||top.score<.63||ranked.Count>1&&top.score-ranked[1].score<.012,top.score);
        }
        var c=Rank(true,cn,Chinese);var l=Rank(false,en,Latin);
        Chinese=c.name;ChineseUncertain=c.uncertain;
        Latin=l.name;LatinUncertain=l.uncertain;
        static string Fit(string script,string family,bool uncertain,double score) =>
            $"{script} · {family}"+(score<=0?"（缺少清晰样字）":uncertain?"（需核对）":"");
        Notes=Fit("中文",Chinese,c.uncertain,c.score)+"\n"+Fit("英文与数字",Latin,l.uncertain,l.score);
    }
    public string Face(string text)=>Cjk(text)?Chinese:Latin;
    public bool Uncertain(string text)=>Cjk(text)?ChineseUncertain:LatinUncertain;
    public static double Em(string text,string family,Mark r)
    {
        if(text.Length==0)return 1.75;
        using var font=Typeface(family,120);
        font.MeasureText(text,out var bbox);
        if(bbox.Width<1||bbox.Height<1)return 1.75;
        double byWidth=r.W*120/bbox.Width,byHeight=r.H*120/bbox.Height;
        double low=text.Length>=10?.50:.73;
        return Mm(Math.Clamp(byWidth,Math.Max(.5,byHeight*low),Math.Max(.6,byHeight*1.24)));
    }
    // Compare what a 600-dpi printer would actually draw to the corresponding
    // photographic line. The detector provides a search window, not the final
    // baseline or font size. No anisotropic scaling is used for fitting.
    public double FitLine(Element e,string text,Mark ink)
    {
        if(text.Length is 0 or >110||ink.H is <.55 or >10||ink.W<.5)return 0;
        var area=Pixels(ink.Expand(Math.Max(.48,ink.W*.035),.35));
        if(area.Width<4||area.Height<4)return 0;
        using var src=new Mat(gray,area);
        double kx=Render.Scale/sx,ky=Render.Scale/sy;
        using var target=src.Resize(new Size((int)Math.Round(area.Width*kx),(int)Math.Round(area.Height*ky)),0,0,InterpolationFlags.Cubic);
        target.ConvertTo(target,MatType.CV_8UC1,-1,205);
        using var black=new SKPaint{Color=SKColors.Black,IsAntialias=true};
        var best=double.NegativeInfinity;
        (double em,double x,double y,double w,double h) hit=default;
        using var score=new Mat();
        for(int step=-14;step<=14;step++)
        {
            double em=Mm(e.TextMm*(1+step*.0036));
            using var font=Typeface(e.Font,(float)(em*Render.Scale));
            font.MeasureText(text,out var bounds,black);
            int w=(int)Math.Ceiling(bounds.Width),h=(int)Math.Ceiling(bounds.Height);
            if(w<4||h<5||w+4>target.Width||h+4>target.Height)continue;
            using var raster=new SKBitmap(w+4,h+4,SKColorType.Gray8,SKAlphaType.Opaque);
            using var canvas=new SKCanvas(raster);
            canvas.Clear(SKColors.White);
            canvas.DrawText(text,2-bounds.Left,2-bounds.Top,SKTextAlign.Left,font,black);canvas.Flush();
            using var raw=Mat.FromPixelData(h+4,w+4,MatType.CV_8UC1,raster.GetPixels(),raster.RowBytes);
            using var model=raw.Threshold(144,255,ThresholdTypes.BinaryInv);
            Cv2.GaussianBlur(model,model,new Size(9,9),Math.Clamp(kx*.73,.75,2.4));
            Cv2.MatchTemplate(target,model,score,TemplateMatchModes.CCorrNormed);
            Cv2.MinMaxLoc(score,out _,out double fit,out _,out Point pos);
            fit-=Math.Abs(step)*.0003;
            if(fit<=best)continue;
            best=fit;
            hit=(em,area.X/sx+Render.Mm(pos.X+2),area.Y/sy+Render.Mm(pos.Y+2),Render.Mm(w),Render.Mm(h));
        }
        if(best<.65){e.NeedsReview=true;return best;}
        if(best<.80)e.NeedsReview=true;
        e.TextMm=hit.em;
        if(e.Barcode)
        {
            e.CaptionX=Mm(Math.Clamp(hit.x-e.X,-2,4));
            e.CaptionY=Mm(Math.Clamp(hit.y+(hit.h-hit.em)*.5-(e.Y+e.H+.12),-.1,1.5));
        }
        else if(!e.Frame)
        {
            e.H=Mm(Math.Max(hit.h+.16,e.TextMm*1.08));
            e.X=Mm(Math.Max(.02,hit.x));
            e.Y=Mm(Math.Max(.02,hit.y+(hit.h-e.H)*.5));
            e.W=Mm(Math.Min(width-e.X,Math.Max(hit.w+.2,Render.TextWidth(text,e)+.12)));
        }
        return best;
    }
    // A Chinese field title and a long Latin value often have different
    // baselines. Locate the gap just after the colon in the actual ink, then
    // estimate the two sizes independently. Keep bindings intact on the value.
    public bool TryFieldPair(Element row,string printed,Mark ink,out Element label,out Element value)
    {
        label=value=row;
        int colon=row.Content.IndexOfAny([':', '：']);
        if(colon<2||colon>22||row.Frame||printed.Length<colon+4)return false;
        var title=row.Content[..(colon+1)];
        if(!(Cjk(title)||title[..^1]=="CMIIT ID")||!printed.StartsWith(title,StringComparison.Ordinal))return false;
        var body=printed[title.Length..].TrimStart();
        if(body.Length<3||Cjk(body)||!char.IsAsciiLetterOrDigit(body[0]))return false;
        var rect=Pixels(ink);
        if(rect.Width<20||rect.Height<8)return false;
        var left=row.Copy();left.Content=title;left.Font=Face(title);
        var right=row.Copy();right.Content=row.Content[title.Length..].TrimStart();right.Font=Face(body);
        var id=title[..^1];
        left.Name=id+"标头";right.Name=id;
        var titleWidth=Render.TextWidth(title,left);
        var bodyWidth=Render.TextWidth(body,right);
        int aim=(int)Math.Round(rect.Width*titleWidth/(titleWidth+bodyWidth));
        int tolerance=Math.Max(2,(int)Math.Round(rect.Height*.22));
        using var pixels=new Mat(mask,rect);
        using var profile=new Mat();
        Cv2.Reduce(pixels,profile,ReduceDimension.Row,ReduceTypes.Max,MatType.CV_8U);
        profile.GetArray(out byte[] cols);
        var gap=ColonGap(rect,id,body,row.Font);
        int split=gap?.split??Enumerable.Range(1,rect.Width-2).Where(i=>Math.Abs(i-aim)<=tolerance&&cols[i]==0)
            .OrderBy(i=>Math.Abs(i-aim)).FirstOrDefault();
        if(split==0)return false;
        bool Measure(Element piece,string text,Rect box)
        {
            var region=Ink(MarkOf(box),false);
            var size=Em(text,piece.Font,region);
            if(size<row.TextMm*.82||size>row.TextMm*1.18)return false;
            piece.TextMm=size;piece.NeedsReview=false;
            var confidence=FitLine(piece,text,region);
            if(confidence<.70)return false;
            if(gap is {} measured&&measured.right>=Math.Max(2,rect.Height*.24))
            {
                if(Math.Abs(piece.X-region.X)>region.H*.4)return false;
                using var font=Typeface(piece.Font,(float)(piece.TextMm*Render.Scale));
                font.MeasureText(text,out var bounds);
                double span=bounds.Width/Render.Scale;
                if(piece==left&&Math.Abs(span-region.W)>.35)return false;
                // The detected line may stop above a descender. In that case
                // its left edge is the stem, while the rendered bounds include
                // the overhang. Use the far end when it confirms the fit.
                double endAligned=region.X+region.W-span;
                bool overhang=bounds.Left<0&&Math.Abs(piece.X-endAligned)<=1/sx;
                double target=piece==left||overhang?endAligned:region.X;
                // Subpixel template matching is more precise than snapping a
                // good fit back to a whole pixel of the source photograph.
                if(Math.Abs(piece.X-target)>1/sx)
                {
                    piece.X=Mm(target);
                    piece.W=Mm(Math.Min(width-piece.X,Math.Max(span+.2,Render.TextWidth(text,piece)+.12)));
                    if(piece.X<0||piece.W<span)return false;
                }
            }
            else if(piece.NeedsReview)return false;
            piece.NeedsReview|=row.NeedsReview||Uncertain(text);
            return true;
        }
        if(!Measure(left,title,new(rect.X,rect.Y,split,rect.Height))||
           !Measure(right,body,new(rect.X+split,rect.Y,rect.Width-split,rect.Height)))return false;
        // A full-width colon can include an empty advance beyond its last dot.
        using var titleFont=Typeface(left.Font,(float)(left.TextMm*Render.Scale));
        titleFont.MeasureText(title,out var titleBounds);
        if(left.X+titleBounds.Width/Render.Scale>right.X)return false;
        label=left;value=right;
        return true;
    }
    // Recover a visible gap even when OCR returned adjacent letters. The split
    // follows measured glyph advances and blank columns, never a product name.
    List<(int pos,int x,int end)> Gaps(string text,Mark mark)
    {
        List<(int,int,int)> results=[];
        if(text.Length is <2 or >140)return results;
        var rect=Pixels(mark);
        if(rect.Width<6||rect.Height<6)return results;
        using var section=new Mat(mask,rect);
        using var row=new Mat();
        Cv2.Reduce(section,row,ReduceDimension.Row,ReduceTypes.Max,MatType.CV_8U);
        row.GetArray(out byte[] profile);
        List<(int x,int end)> gaps=[];
        for(int i=0;i<profile.Length;)
        {
            if(profile[i]>0){i++;continue;}
            int a=i;
            while(i<profile.Length&&profile[i]==0)i++;
            if(a>0&&i<profile.Length&&i-a>=Math.Max(4,rect.Height*.27))gaps.Add((a,i));
        }
        if(gaps.Count==0)return results;
        using var font=Typeface(Face(text),60);
        var positions=Enumerable.Range(1,text.Length-1).Select(i=>font.MeasureText(text[..i])).ToArray();
        double total=font.MeasureText(text);
        double remove=gaps.Sum(g=>Math.Max(0,g.end-g.x-rect.Height*.12));
        int last=0;double shift=0;
        foreach(var gap in gaps)
        {
            double cut=(gap.x+rect.Height*.06-shift)/Math.Max(1,rect.Width-remove)*total;
            int k=Enumerable.Range(1,text.Length-1).MinBy(i=>Math.Abs(positions[i-1]-cut));
            if(k>last){results.Add((k,gap.x,gap.end));last=k;}
            shift+=Math.Max(0,gap.end-gap.x-rect.Height*.12);
        }
        return results;
    }
    public IEnumerable<TextLine> Separate(TextLine line)
    {
        var ink=Ink(line.Region);
        string raw=line.Text.Trim().Normalize(NormalizationForm.FormKC);
        if(raw.Length<2||line.Region.H>4||PhotoText.Fixed(raw)||Analyzer.Key(raw) is "standard" or "capacity"||raw.Contains(" ")&&Analyzer.Key(raw)=="name"){yield return line;yield break;}
        if(Regex.IsMatch(raw,@"[\u3400-\u9fff]\.www\.",RegexOptions.IgnoreCase))
        {
            var corrected=Regex.Replace(raw,@"(?<=[\u3400-\u9fff])\.(?=www\.)",":",RegexOptions.IgnoreCase);
            if(Similarity(corrected,Face(raw),ink)>Similarity(raw,Face(raw),ink))raw=corrected;
        }
        var compact=Regex.Replace(raw,@"\s+","");
        var gaps=Gaps(compact,ink);
        if(Analyzer.Key(raw)==null)
        {
            var gap=gaps.OrderByDescending(g=>g.end-g.x).FirstOrDefault();
            if(gap.end-gap.x>ink.H*sy*.84&&gap.pos>0&&gap.pos<compact.Length)
            {
                yield return new(compact[..gap.pos],line.Score,new(ink.X,ink.Y,gap.x/sx,ink.H));
                yield return new(compact[gap.pos..],line.Score,new(ink.X+gap.end/sx,ink.Y,ink.W-gap.end/sx,ink.H));
                yield break;
            }
        }
        string restored=compact;
        foreach(var g in gaps.OrderByDescending(g=>g.pos))
        {
            if(char.IsLetterOrDigit(compact[g.pos-1])&&char.IsLetterOrDigit(compact[g.pos])&&
                !(char.IsDigit(compact[g.pos-1])&&char.IsDigit(compact[g.pos])))
                restored=restored.Insert(g.pos," ");
        }
        if(restored!=raw&&!raw.Contains("://")&&Similarity(restored,Face(raw),ink)>.02+Similarity(raw,Face(raw),ink))raw=restored;
        yield return line with{Text=raw};
    }
    // Verify both printed characters separately. Recognizing just the top glyph
    // of a vertical mark must not turn it into a large single-character title.
    public List<TextLine> Certificate(Mark frame)
    {
        var lines=new List<TextLine>();
        foreach(var (glyph,cy) in new[]{("合",.337),("格",.548)})
        {
            double best=0;
            Mark? hit=null;
            foreach(double size in new[]{.17,.196,.218})
            foreach(double dx in new[]{0,-.018,.018})
            foreach(double dy in new[]{0,-.03,.03})
            {
                var r=Ink(new Mark(frame.CX+frame.W*(dx-size/2),frame.Y+frame.H*(cy+dy-size/2),
                    frame.W*size,frame.H*size),false);
                if(r.W<frame.W*.11||r.H<frame.H*.11)continue;
                double confidence=Similarity(glyph,Chinese,r);
                if(confidence<=best)continue;
                best=confidence;hit=r;
            }
            if(hit==null||best<.50)return [];
            lines.Add(new TextLine(glyph,best>.78?.96:.84,hit));
        }
        return lines;
    }
}
