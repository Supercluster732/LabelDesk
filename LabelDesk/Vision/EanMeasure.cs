using LabelDesk.Printing;
using OpenCvSharp;

namespace LabelDesk.Vision;
internal static class EanMeasure
{
    // A wide digit row is not necessarily dot type. Compare the actual
    // decoded shapes below both six-digit halves of the guard bars.
    internal static void Fit(Mat gray,double width,double height,Mark body,string text,Element item)
    {
        if(!Fields.Ean(text))return;
        double sx=gray.Width/width,sy=gray.Height/height;
        double unit=body.W*sx/95;
        if(unit<1.25)return;
        var band=Geometry.Pixels(new Mark(body.X-12*unit/sx,body.Y+body.H-.48,body.W+14*unit/sx,1.6+10*unit/sx),gray,width,height);
        if(band.Width<30||band.Height<12)return;
        using var patch=new Mat(gray,band);
        patch.GetArray(out byte[] pix);
        int origin=(int)Math.Round(body.X*sx)-band.X,baseline=(int)Math.Round((body.Y+body.H)*sy)-band.Y;
        double Score(int digit,int x,int y,double size)
        {
            if(x<0||x+5*size>=band.Width||y<0||y+7*size>band.Height)return -1;
            double ink=0,sum=0,sum2=0;int n=0;
            for(int j=0;j<7;j++)
            for(int k=0;k<5;k++)
            {
                int row=(int)(y+(j+.5)*size),col=(int)(x+(k+.5)*size);
                double v=255-pix[row*band.Width+col];
                if(EanDigits.Ink(text[digit],k,j)){ink+=v;n++;}
                sum+=v;sum2+=v*v;
            }
            return (ink-sum*n/35)/Math.Sqrt(Math.Max(1,(n-n*n/35d)*(sum2-sum*sum/35)));
        }
        double best=0,pitch=0;int top=0;
        int spread=(int)Math.Ceiling(unit);
        for(int y=Math.Max(0,baseline-(int)(.28*sy));y<=baseline+.43*sy;y++)
        for(int p=0;p<=6;p++)
        {
            double size=unit*(1.02+p*.04);
            double q=0;
            for(int i=1;i<=12;i++)
            {
                double score=0;
                int x=origin+(int)Math.Round(EanDigits.Start(i)*unit);
                for(int d=-spread;d<=spread;d++)score=Math.Max(score,Score(i,x+d,y,size));
                q+=score;
            }
            if(q/12>best){best=q/12;pitch=size;top=y;}
        }
        if(best<.62)return;
        int first=origin+(int)Math.Round(EanDigits.Start(0)*unit);
        int offset=Enumerable.Range(-spread,spread*5).MaxBy(i=>Score(0,first+i,top,pitch));
        item.MatrixEan=true;
        item.CaptionX=Math.Round(offset/sx,3);
        item.TextMm=Math.Round(7*pitch/sy,3);
        item.CaptionY=Math.Round(Math.Clamp((band.Y+top)/sy-body.Y-body.H-.12,-.1,.7),3);
        if(best<.74)item.NeedsReview=true;
    }
}
