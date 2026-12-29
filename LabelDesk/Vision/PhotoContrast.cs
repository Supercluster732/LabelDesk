using OpenCvSharp;
namespace LabelDesk.Vision;

internal static class PhotoContrast
{
    // Glare may join the carrier, adjacent white panels and paper corners
    // into one connected component. Vote with the individual white spaces
    // between bars instead. Both edges have to agree across many columns.
    static List<Rect> Islands(Mat gray,int threshold,double sx,double sy)
    {
        gray.GetArray(out byte[] pixels);
        int w=gray.Width,h=gray.Height,near=Math.Max(3,(int)Math.Round(.36*sy));
        List<(int x,int y,int end)> runs=[];
        for(int x=0;x<w;x++)
        {
            int start=0;
            for(int y=0;y<=h;y++)
            {
                if(y<h&&pixels[y*w+x]>threshold)continue;
                if(y-start>=sy*1.7&&y-start<h*.48)runs.Add((x,start,y));
                start=y+1;
            }
        }
        List<Rect> candidates=[];
        foreach(var group in runs.GroupBy(z=>(z.y/near,z.end/near)).OrderByDescending(g=>g.Count()).Take(64))
        {
            if(group.Count()<sx)break;
            int a=(int)Math.Round(group.Average(z=>z.y)),b=(int)Math.Round(group.Average(z=>z.end));
            var similar=runs.Where(z=>Math.Abs(z.y-a)<=near&&Math.Abs(z.end-b)<=near).ToList();
            for(int start=0;start<similar.Count;)
            {
                int stop=start+1;
                while(stop<similar.Count)
                {
                    int left=similar[stop-1].x,right=similar[stop].x;
                    if(right-left>=sx*.36&&stop-start>sx*2&&similar.Count-stop>sx*2)
                    {
                        int margin=(int)Math.Round(sx);
                        bool clear=similar[stop-margin].x>=left-margin-1&&similar[stop+margin].x<=right+margin+1;
                        if(clear)break;
                    }
                    if(right-left>sx*4.3)
                    {
                        // A printed digit can interrupt otherwise white runs
                        // across the entire EAN strip. Verify that the intervening
                        // columns are bright in its bar body before bridging.
                        if(b-a<sy*5||right-left>sx*14)break;
                        int centre=(a+b*2)/3,light=0;
                        for(int x=left;x<right;x++)if(pixels[centre*w+x]>threshold)light++;
                        if(light<.18*(right-left))break;
                    }
                    stop++;
                }
                var piece=similar.GetRange(start,stop-start);
                start=stop;
                int width=piece[^1].x-piece[0].x+1;
                if(width<sx*8||width<(b-a)*1.65||piece.Count<Math.Max(width*.11,sx*2))continue;
                int top=piece.Select(z=>z.y).Order().ElementAt(piece.Count/2);
                int bottom=piece.Select(z=>z.end).Order().ElementAt(piece.Count/2);
                candidates.Add(new(piece[0].x,top,width,bottom-top));
            }
        }
        List<Rect> result=[];
        foreach(var candidate in candidates.OrderByDescending(p=>p.Height).ThenByDescending(p=>p.Width))
        {
            var r=candidate;
            foreach(var other in result.Where(q=>q.Height>candidate.Height*1.4&&(q&candidate).Height>candidate.Height*.5))
            {
                var cols=runs.Where(z=>z.x>=r.Left&&z.x<r.Right&&(z.x<other.Left||z.x>=other.Right)&&
                    Math.Abs(z.y-r.Top)<=near&&Math.Abs(z.end-r.Bottom)<=near).Select(z=>z.x).ToArray();
                if(cols.Length>0)r=new Rect(cols[0],r.Top,cols[^1]-cols[0]+1,r.Height);
            }
            if(r.Width<sx*8)continue;
            // Long white runs by themselves may be inverted bars. A positive
            // island also has light, blank margins outside the encoded span.
            int filled=0,total=0;
            for(int y=r.Top+r.Height/4;y<r.Top+r.Height*3/5;y++)
            for(int x=0;x<(int)Math.Round(sx);x++)
            {
                if(pixels[y*w+r.Left+x]>threshold)filled++;
                if(pixels[y*w+r.Right-x-1]>threshold)filled++;
                total+=2;
            }
            if(filled<total*.78)continue;
            // A reflection above a white margin can erase its outer corner
            // from the vertical run list. Follow the bright, blank body as
            // far as the measured change to the darker inter-panel gap.
            int Extend(int x,int direction)
            {
                int limit=Math.Min((int)(4.5*sx),r.Width/6),extra=0;
                int y0=r.Top+r.Height/4,y1=r.Top+3*r.Height/4;
                int above=r.Top-near,below=r.Bottom+near;
                for(int i=1;i<=limit;i++)
                {
                    int col=x+i*direction;
                    if(col<0||col>=w)break;
                    int sum=0,high=0;
                    for(int y=y0;y<y1;y++)
                    {
                        int v=pixels[y*w+col];
                        sum+=v;
                        if(v>threshold)high++;
                    }
                    if(high<.86*(y1-y0))break;
                    int outer=Math.Min(above<0?255:pixels[above*w+col],below>=h?255:pixels[below*w+col]);
                    if(sum/(y1-y0)<outer+28)break;
                    extra=i;
                }
                return extra;
            }
            int extraLeft=Extend(r.Left,-1),extraRight=Extend(r.Right-1,1);
            r=new Rect(r.X-extraLeft,r.Y,r.Width+extraLeft+extraRight,r.Height);
            if(result.Any(b=>(b&r).Width*(b&r).Height>r.Width*r.Height*.4))continue;
            using var patch=new Mat(gray,r);
            using var grad=patch.Sobel(MatType.CV_16S,1,0);
            using var abs=new Mat();Cv2.ConvertScaleAbs(grad,abs);
            if(Cv2.Mean(abs).Val0>=30)result.Add(r);
        }
        return result;
    }
    // The original aligned photo remains visible in the editor. Analyse a dark
    // carrier in positive polarity, except for the independent light islands.
    internal static Mat Positive(Mat aligned,Scan s)
    {
        using var gray=aligned.CvtColor(ColorConversionCodes.BGR2GRAY);
        using var small=gray.Resize(new Size(120,80),0,0,InterpolationFlags.Area);
        small.GetArray(out byte[] v);
        Array.Sort(v);
        double sx=gray.Width/s.Width,sy=gray.Height/s.Height;
        if(v[v.Length/2]>135||v[v.Length/2]-v[v.Length/10]>v[v.Length*9/10]-v[v.Length/2]+20)
            return aligned.Clone();
        s.DarkBackground=true;
        int threshold=Math.Max(v[v.Length/2]+32,v[v.Length*98/100]-45);
        var boxes=Islands(gray,threshold,sx,sy);
        using var rev=new Mat();
        Cv2.BitwiseNot(gray,rev);
        foreach(var r in boxes.Where(b=>b.Width>8*sx&&b.Width>b.Height*1.6))
        {
            s.Panels.Add(new(r.X/sx,r.Y/sy,r.Width/sx,r.Height/sy));
            var clear=Geometry.Clip(new Rect(r.X-2,r.Y-1,r.Width+4,r.Height+2),gray);
            Cv2.Rectangle(rev,clear,Scalar.White,-1);
            var core=new Rect(r.X+2,r.Y+1,r.Width-4,r.Height-2);
            using var part=new Mat(gray,core);
            using var dest=new Mat(rev,core);
            part.CopyTo(dest);
        }
        // Estimate paper brightness independently of thin glyph strokes.
        using var kernel=Cv2.GetStructuringElement(MorphShapes.Rect,new Size(2*(int)(sx*.6)+1,2*(int)(sy*.6)+1));
        using var background=rev.MorphologyEx(MorphTypes.Close,kernel);
        Cv2.AddWeighted(rev,1.5,background,-1.5,238,rev);
        var result=rev.CvtColor(ColorConversionCodes.GRAY2BGR);
        s.AnalysisImage=result.ImEncode(".png");
        return result;
    }
}
