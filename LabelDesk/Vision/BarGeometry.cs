using OpenCvSharp;

namespace LabelDesk.Vision;

// Fallback for transparent stickers whose four sides do not form a closed
// contour. Estimate both vanishing directions from repeated edges, then
// look for the faint paper seam outside the printed barcodes.
internal static class BarGeometry
{
    static double Median(IEnumerable<double> values)
    {
        var a=values.Order().ToArray();
        return a.Length==0?0:(a[a.Length/2]+a[(a.Length-1)/2])*.5;
    }
    static (double k,double b) Fit(List<(double x,double slope)> samples)
    {
        if(samples.Count==0)return (0,0);
        double span=samples.Max(a=>a.x)-samples.Min(a=>a.x);
        var k=Median(from a in samples from b in samples
            where a.x-b.x>Math.Max(12,span*.12) select (a.slope-b.slope)/(a.x-b.x));
        k=Math.Clamp(k,-.00032,.00032);
        return(k,Median(samples.Select(a=>a.slope-k*a.x)));
    }
    static void Vertical(Mat gray,Mark r,List<(double,double)> axes)
    {
        int dy=(int)Math.Round(r.H*.38),top=(int)(r.CY-dy*.5)-1;
        int size=(int)Math.Min(44,r.W*.1),pad=Math.Clamp(dy/3,6,18);
        if(dy<5||top<0||top+dy+3>gray.Height)return;
        using var scores=new Mat();
        foreach(double u in new[]{.14,.4,.6,.86})
        {
            int x=(int)Math.Round(r.X+r.W*u);
            if(x-size-pad<0||x+size+pad>gray.Width)continue;
            using var a=new Mat(gray,new Rect(x-size,top,2*size,3));
            using var b=new Mat(gray,new Rect(x-size-pad,top+dy,2*(size+pad),3));
            Cv2.MatchTemplate(b,a,scores,TemplateMatchModes.CCoeffNormed);
            scores.GetArray(out float[] table);
            int i=Array.IndexOf(table,table.Max());
            if(i==0||i==table.Length-1||table[i]<.55)continue;
            double d=table[i-1]+table[i+1]-2*table[i];
            if(Math.Abs(d)<.0001)continue;
            double shift=i-pad+.5*(table[i-1]-table[i+1])/d;
            if(Math.Abs(shift)<.24*dy)axes.Add((x,shift/dy));
        }
    }
    static (double y,double slope) Horizontal(Mat gray,Mark r)
    {
        var area=Geometry.Pixels(new Mark(r.X,r.Y-r.H*.5,r.W,r.H*1.3),gray,gray.Width,gray.Height);
        using var src=new Mat(gray,area);
        using var grad=src.Sobel(MatType.CV_32F,0,1,3,.25);
        grad.GetArray(out float[] energy);
        int w=area.Width;
        for(int i=0;i<energy.Length;i++)energy[i]=Math.Min(90,Math.Abs(energy[i]));
        double score=0,best=0,level=r.Y;
        var offsets=new int[w];
        for(int k=-50;k<=50;k++)
        {
            double slope=k*.002;
            for(int i=0;i<w;i++)offsets[i]=i+w*(int)Math.Round((i-w*.5)*slope);
            int pad=1+(int)Math.Ceiling(w*.5*Math.Abs(slope));
            int start=Math.Max(pad,(int)(r.Y-area.Y-r.H*.24));
            int stop=Math.Min(area.Height-pad,(int)(r.Y-area.Y+r.H*.32));
            for(int y=start;y<stop;y++)
            {
                float sum=0;
                for(int i=0;i<w;i++)sum+=energy[y*w+offsets[i]];
                if(sum>score){score=sum;best=slope;level=area.Y+y+.5;}
            }
        }
        return (level,best);
    }

    public static double[]? Find(Mat gray,List<ReadCode> codes,double aspect,out bool reliable,double width)
    {
        reliable=false;
        var bars=codes.Where(b=>b.Type!="QR"&&b.Region.H>=10).Select(b=>b.Region).Take(24).ToArray();
        if(bars.Length<2)return null;
        int w=gray.Width,h=gray.Height;
        double mid=(bars.Min(p=>p.X)+bars.Max(p=>p.X+p.W))*.5;
        List<(double,double)> vertical=[],horizontal=[];
        foreach(var r in bars)
        {
            Vertical(gray,r,vertical);
            horizontal.Add(Horizontal(gray,r));
        }
        if(vertical.Count<4)return null;
        var (m,c)=Fit(vertical);var (n,d)=Fit(horizontal);
        double ty=bars.Select((p,i)=>horizontal[i].Item1+horizontal[i].Item2*(mid-p.CX)).Min();
        double Project(double x,double y)=>x+(ty-y)*(m*x+c);
        double lx=bars.Min(p=>Project(p.X,p.CY)),rx=bars.Max(p=>Project(p.X+p.W,p.CY));
        double span=(rx-lx)/.935;
        // If several long symbols share a common pitch, the module count
        // constrains the scale even where the sticker is nearly invisible.
        // Only use this prior close to the measured extent. Measured edges win.
        if(width>0&&span>0)
        {
            double dots=width*Printing.Render.Scale;
            List<double> estimates=[];
            foreach(var code in codes.Where(b=>b.Type=="Code128"&&b.Text.Length>=10&&b.Region.H>=10))
            {
                var p=code.Region;
                double actual=Project(p.X+p.W,p.CY)-Project(p.X,p.CY);
                int modules=Codecs.Encode(Kind.Code128,code.Text).Width;
                double pitch=actual*dots/(span*modules);
                if(pitch<1||Math.Abs(pitch-Math.Round(pitch))>.36)continue;
                double estimate=actual*dots/(Math.Round(pitch)*modules);
                if(Math.Abs(estimate/span-1)<.085)estimates.Add(estimate);
            }
            if(estimates.Count>=2&&estimates.Max()/estimates.Min()<1.045)
                span=Math.Max(span,Median(estimates));
        }
        if(span<w*.32||span>w*1.04||span/aspect>h*1.16)return null;
        double left=lx-.032*span,right=Math.Max(rx+.033*span,left+span),top=ty-.04*span,bottom=top+span/aspect;
        gray.GetArray(out byte[] image);
        int At(int x,int y)=>image[Math.Clamp(y,0,h-1)*w+Math.Clamp(x,0,w-1)];
        List<double> bg=[];
        for(int i=1;i<24;i++)for(int j=1;j<21;j++)
            bg.Add(At((int)(left+i*span/24),(int)(top+j*(bottom-top)/21)));
        bool dark=Median(bg)<132;
        // Cap responses so a few black letters, scratches or reflections
        // cannot outweigh a long, low-contrast paper edge.
        (double at,double score,double slope) Rim(bool alongX,double origin,double lo,double hi,double expected)
        {
            int a=(int)(alongX?left+.05*span:top+.06*span);
            int b=(int)(alongX?right-.05*span:bottom-.055*span);
            double best=0,found=expected,tilt=0;
            for(int k=-5;k<=5;k++)
            for(int pos=(int)(origin+span*lo);pos<=origin+span*hi;pos++)
            {
                if(pos<4||pos>=(alongX?h:w)-4)continue;
                double slope=(alongX?n*pos+d:m*pos+c)+k*.004;
                int sum=0,count=0;
                for(int u=a;u<b;u+=2)
                {
                    int v=(int)Math.Round(pos+(u-(alongX?mid:ty))*slope);
                    if(v<3||v>=(alongX?h:w)-3||u<0||u>=(alongX?w:h))continue;
                    int off=alongX?v*w+u:u*w+v,step=alongX?w:1;
                    int near=image[off-step]+2*image[off]+image[off+step];
                    int e=image[off-3*step],f=image[off+3*step];
                    int sample=(near-2*(e+f))*(dark?1:-1);
                    sum+=Math.Clamp(sample,-24,24)-(Math.Abs(e-f)>20?24:0);
                    count++;
                }
                double value=sum/(4.0*Math.Max(1,count))-.09*Math.Abs(k);
                if(value>best){found=pos;best=value;tilt=slope;}
            }
            return (found,best,tilt);
        }
        var l=Rim(false,lx,dark?-.078:-.055,dark?-.003:-.01,left);
        var rgt=Rim(false,rx,dark?.003:.01,dark?.078:.055,right);
        var up=Rim(true,ty,dark?-.04:-.05,-.01,top);
        if(l.score>.8)left=l.at;
        if(rgt.score>.8||rgt.score>.55&&l.score>2&&Math.Abs(rgt.at-right)<.025*span)right=rgt.at;
        else right=Math.Max(right,left+span);
        if(up.score>.85||up.score>.65&&l.score>2)top=up.at;
        double nominal=(right-left)/aspect;
        bottom=top+nominal*Math.Clamp(1+nominal*m*.45,.89,1.11);
        var down=Rim(true,bottom,-.042,.047,bottom);
        double last=bars.Max(b=>b.Y+b.H*.65);
        if(down.score>1.3&&down.at>last+.025*span)bottom=down.at;
        else bottom=Math.Max(bottom,last+.052*span);
        if(bottom-top>nominal*1.21||bottom>h*1.06)return null;
        var coords=new List<double>();
        foreach(var (x,y) in new[]{(left,top),(right,top),(right,bottom),(left,bottom)})
        {
            double v=Math.Clamp(m*x+c,-.23,.23);
            double u=Math.Clamp(n*y+d,-.14,.14);
            double X=(x+v*(y-ty-u*mid))/(1-v*u),Y=y+u*(X-mid);
            coords.Add(Math.Clamp(X/(w-1),0,1));coords.Add(Math.Clamp(Y/(h-1),0,1));
        }
        reliable=bars.Length>=3&&vertical.Count>=6&&new[]{l.score,rgt.score,up.score,down.score}.Count(a=>a>.8)>=2;
        return coords.ToArray();
    }
}
