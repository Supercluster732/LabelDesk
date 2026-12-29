using OpenCvSharp;
using ZXing.Common;
namespace LabelDesk.Vision;

// Match a decoded (or legible) candidate against the black/white module
// sequence on the photograph. No digit is derived from a previous device.
internal static class PhotoCodes
{
    static bool SamePlace(Mark a,Mark b)=>Math.Abs(a.CY-b.CY)<Math.Max(a.H,b.H)*.48&&
        Math.Abs(a.CX-b.CX)<Math.Max(a.W,b.W)*.32;
    static bool Readable(Scan s,ReadCode b)=>s.Lines.Any(l=>Math.Abs(l.Region.CY-b.Region.CY)<b.Region.H*.6+4&&
        Fields.Normal(l.Text).EndsWith(b.Text,StringComparison.Ordinal));
    public static void Reconcile(Scan s,Mat gray,Mat original)
    {
        List<ReadCode> chosen=[];
        foreach(var b in s.Codes)
        {
            int i=chosen.FindIndex(c=>c.Type==b.Type&&SamePlace(c.Region,b.Region));
            if(i<0){chosen.Add(b);continue;}
            var first=chosen[i];
            if(first.Text==b.Text)continue;
            bool hit=Readable(s,b),oldHit=Readable(s,first);
            if(hit&&!oldHit)chosen[i]=b;
            if(hit==oldHit)s.Notes.Add("同一条码在原图和校正图的读数不一致，请核对");
        }
        s.Codes=chosen;
        // Long identifiers are often too dense for a single scan line. Only
        // accept a proposed value if its encoded bars also match the photo.
        foreach(var line in s.Lines.Where(l=>Analyzer.Key(l.Text)=="eid"))
        {
            string value=Fields.Normal(line.Text)[3..];
            if(value.Length!=32||s.Codes.Any(b=>b.Text==value))continue;
            var blocks=s.Panels.Where(m=>m.W>line.Region.W*.85&&Math.Abs(m.CY-line.Region.CY)<10)
                .Concat(Adjacent(gray,s,line.Region));
            foreach(var block in blocks)
            {
                if(s.Codes.Any(c=>SamePlace(c.Region,block)))continue;
                var candidate=new ReadCode("Code128",value,block);
                var hit=Measure(s,gray,candidate,block);
                if(hit.quality<.76)continue;
                bool decoded=ReadEnhanced(original,s,hit.code);
                s.Codes.Add(hit.code with{PatternOnly=!decoded,Enhanced=decoded});
                break;
            }
        }
        for(int i=0;i<s.Codes.Count;i++)
        {
            var b=s.Codes[i];
            if(b.Type=="QR")continue;
            var panel=s.Panels.FirstOrDefault(p=>SamePlace(p,b.Region));
            if(panel==null&&b.Type!="Code128")continue;
            var match=Measure(s,gray,b,panel??b.Region);
            if(match.quality>.58&&(panel!=null||match.code.Compact))s.Codes[i]=match.code;
        }
    }

    // Re-read the unmodified aligned photograph independently. OCR and the
    // profile match only propose the search window, never the decoded digits.
    static bool ReadEnhanced(Mat original,Scan s,ReadCode code)
    {
        var box=Geometry.Pixels(code.Region.Expand(2.7,0),original,s.Width,s.Height);
        if(box.Width<30||box.Height<6)return false;
        using var patch=new Mat(original,box);
        using var gray=patch.CvtColor(ColorConversionCodes.BGR2GRAY);
        foreach(double k in new[]{3,2,4,1.5,2.5,3.5})
        {
            using var wide=gray.Resize(new Size(Math.Min(5000,(int)Math.Round(gray.Width*k)),gray.Height),0,0,InterpolationFlags.Cubic);
            if(Codecs.Decode(wide,false,false)?.Text==code.Text)return true;
            foreach(var (sigma,gain) in new[]{(1.4,1.65),(2.6,2),(6,2.3)})
            {
                using var enhanced=wide.GaussianBlur(new Size(0,0),sigma);
                Cv2.AddWeighted(wide,gain,enhanced,1-gain,0,enhanced);
                if(Codecs.Decode(enhanced,false,false)?.Text==code.Text)return true;
            }
        }
        return false;
    }

    static IEnumerable<Mark> Adjacent(Mat image,Scan scan,Mark text)
    {
        double sy=image.Height/scan.Height;
        foreach(int sign in new[]{-1,1})
        {
            double top=sign<0?text.Y-7:text.Y+text.H;
            var box=Geometry.Pixels(new Mark(0,top,scan.Width,7),image,scan.Width,scan.Height);
            if(box.Height<sy)continue;
            using var part=new Mat(image,box);
            using var dx=part.Sobel(MatType.CV_32F,1,0);
            using var dy=part.Sobel(MatType.CV_32F,0,1);
            using var prof=new Mat();
            using var signal=(Cv2.Abs(dx)-Cv2.Abs(dy)).ToMat();
            Cv2.Reduce(signal,prof,ReduceDimension.Column,ReduceTypes.Avg,MatType.CV_32F);
            prof.GetArray(out float[] a);
            int peak=Array.IndexOf(a,a.Max()),lo=peak,hi=peak;
            if(a[peak]<25)continue;
            while(lo>0&&a[lo-1]>a[peak]*.35)lo--;
            while(hi+1<a.Length&&a[hi+1]>a[peak]*.35)hi++;
            if(hi-lo>sy)yield return new Mark(0,(box.Y+lo)/sy,scan.Width,(hi-lo+1)/sy);
        }
    }

    static (ReadCode code,double quality) Measure(Scan s,Mat gray,ReadCode code,Mark area)
    {
        double sx=gray.Width/s.Width,sy=gray.Height/s.Height;
        var r=Geometry.Pixels(area,gray,s.Width,s.Height);
        if(r.Width<30||r.Height<7)return (code,0);
        using var patch=new Mat(gray,r);
        using var centre=new Mat(patch,new Rect(0,r.Height/3,r.Width,Math.Max(1,r.Height/4)));
        using var avg=new Mat();
        Cv2.Reduce(centre,avg,ReduceDimension.Row,ReduceTypes.Avg,MatType.CV_32F);
        avg.GetArray(out float[] row);
        var levels=row.Order().ToArray();
        double black=levels[row.Length/12],white=levels[row.Length*9/10];
        if(white-black<35)return (code,0);
        double level=white-(white-black)*.36;
        int margin=area.W>code.Region.W+.7||s.Panels.Contains(area)?Math.Min(9,(int)(sx*.8)):0;
        int l=margin,u=row.Length-margin;
        while(l<u&&row[l]>level)l++;
        while(u>l&&row[u-1]>level)u--;
        if(u-l<r.Width*.45)return (code,0);
        var normal=Codecs.Encode(Analyzer.KindOf(code),code.Text);
        var compact=code.Type=="Code128"?Codecs.Encode(Kind.Code128,code.Text,true):normal;
        double best=-1;
        int start=l,end=u;
        bool auto=false;
        void Test(BitMatrix pattern,bool compressed)
        {
            int count=pattern.Width;
            double fraction=Enumerable.Range(0,count).Count(j=>pattern[j,0])/(double)count;
            int bend=count>300?6:0;
            for(int a=Math.Max(0,l-4);a<=l+4;a++)
            for(int b=u-4;b<=Math.Min(row.Length,u+(count>300?14:4));b++)
            for(int curve=-bend;curve<=bend;curve++)
            {
                double corr=0,sum=0,sum2=0;
                for(int j=0;j<count;j++)
                {
                    double t=(j+.5)/count;
                    double pos=a+t*(b-a)-.5+4*curve*t*(1-t);
                    int k=Math.Clamp((int)pos,0,row.Length-2);
                    double sample=white-row[k]-(pos-k)*(row[k+1]-row[k]);
                    corr+=(pattern[j,0]?1-fraction:-fraction)*sample;
                    sum+=sample;sum2+=sample*sample;
                }
                double q=corr/Math.Sqrt(Math.Max(1,count*fraction*(1-fraction)*(sum2-sum*sum/count)));
                if(q<=best)continue;
                best=q;start=a;end=b;auto=compressed;
            }
        }
        Test(normal,false);
        if(normal.Width!=compact.Width)Test(compact,true);
        // Measure vertical support against the centre profile. This excludes
        // the EAN digits and the carrier background from bar height.
        patch.GetArray(out byte[] pixels);
        double[] score=new double[r.Height];
        double mean=row[start..end].Average();
        for(int j=0;j<score.Length;j++)
            for(int i=start;i<end;i++)score[j]+=(row[i]-mean)*(pixels[j*r.Width+i]-mean);
        int top=r.Height*2/5,bottom=top;
        double threshold=score.Max()*.45;
        while(top>0&&score[top-1]>threshold)top--;
        while(bottom+1<score.Length&&score[bottom+1]>threshold)bottom++;
        if(bottom-top<r.Height*.35)return (code,0);
        var mark=new Mark((r.X+start)/sx,(r.Y+top)/sy,(end-start)/sx,(bottom-top+1)/sy);
        return (code with{Region=mark,Compact=auto},best);
    }
}
