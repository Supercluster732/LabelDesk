using LabelDesk.Printing;
using OpenCvSharp;
using SkiaSharp;

namespace LabelDesk.Vision;

// Coordinate system: rectified photograph. The barcode body is measured
// before rounding its module width to printer dots. OCR only identifies a row.
internal static class CaptionMeasure
{
    internal static double? Inset(Mat gray,double width,double height,Mark bars,Element p,string text,double? anchorX=null)
    {
        double sx=gray.Width/width,sy=gray.Height/height;
        using var font=new SKFont(Render.Face(p.Font,p.Bold),(float)(p.TextMm*Render.Scale))
            {Subpixel=true,LinearMetrics=true,Hinting=SKFontHinting.None,Edging=SKFontEdging.Antialias};
        using var paint=new SKPaint{IsAntialias=true};
        font.MeasureText(text,out var bounds,paint);
        bool above=p.Kind==Kind.Text;
        double length=Render.Mm(bounds.Width),left=p.X+p.CaptionX;
        double cy=above?p.Y+p.H/2:p.Y+p.H+.12+p.CaptionY+p.TextMm/2;
        double gap=above?bars.Y-cy:cy-(bars.Y+bars.H);
        double inkH=Render.Mm(bounds.Height);
        if(length<3||inkH*sy<7||gap<0||gap>2*p.TextMm||
           left+length<bars.X||left>bars.X+bars.W)return null;
        var body=Geometry.Pixels(new Mark(bars.X,bars.Y+bars.H/3,bars.W,bars.H/3).Expand(.7,0),gray,width,height);
        var line=Geometry.Pixels(new Mark(left,cy-inkH/2,length,inkH).Expand(.8,.04),gray,width,height);
        if(body.Width<32||body.Height<4||line.Width<12||line.Height<6)return null;
        using var strip=new Mat(gray,body);
        using var caption=new Mat(gray,line);
        strip.GetArray(out byte[] pixels);
        caption.GetArray(out byte[] letters);
        var levels=pixels.Order().ToArray();
        int paper=levels[levels.Length*90/100],contrast=paper-levels[levels.Length*4/100];
        if(contrast<55)return null;
        // A thin first stroke can disappear at one threshold. Require agreement
        // across local contrast levels, and reject isolated specks.
        static (int left,int right) Span(byte[] data,Rect area,double threshold,int support)
        {
            int first=-1,last=-1;
            for(int x=0;x<area.Width;x++)
            {
                int count=0;
                for(int i=x;i<data.Length;i+=area.Width)if(data[i]<threshold)count++;
                if(count<support)continue;
                if(first<0)first=x;
                last=x;
            }
            return (first,last);
        }
        List<int> distances=[];
        foreach(double fraction in new[]{.36,.38,.40,.42,.44})
        {
            double level=paper-fraction*contrast;
            var bar=Span(pixels,body,level,(body.Height+1)/2);
            var ink=Span(letters,line,level,Math.Max(2,line.Height/14));
            if(bar.left<=0||ink.left<=0||ink.right>=line.Width-1)continue;
            int first=bar.left+body.X,start=ink.left+line.X,end=ink.right+line.X+1;
            if(Math.Abs(first-bars.X*sx)>Math.Max(2,.25*sx)||
               Math.Abs(end-(left+length)*sx)>Math.Max(2,.22*sx)||
               Math.Abs(start-left*sx)>Math.Max(2,.22*sx))continue;
            distances.Add(start-first);
        }
        if(distances.Count<3)
        {
            // On glossy stock the local paper can be much brighter than
            // the spaces in a dense barcode. A single vertical stroke can
            // then fall below the barcode threshold at every exposure.
            int local=letters.Order().ElementAt(letters.Length*94/100);
            List<int> fine=[];
            foreach(double fraction in new[]{.24,.26,.28,.30,.32,.34})
            {
                var bar=Span(pixels,body,paper-contrast*.40,(body.Height+1)/2);
                int support=text.StartsWith('I')?Math.Max(4,line.Height*2/5):Math.Max(3,line.Height/6);
                var ink=Span(letters,line,local-contrast*fraction,support);
                if(ink.left<=0||bar.left<=0||ink.right-ink.left<length*sx*.78)continue;
                int first=bar.left+body.X,start=ink.left+line.X;
                if(Math.Abs(start-left*sx)>Math.Max(3,.33*sx)||Math.Abs(first-bars.X*sx)>Math.Max(2,.25*sx))continue;
                fine.Add(start-first);
            }
            if(fine.Count<4||fine.Max()-fine.Min()>1)return null;
            distances=fine;
        }
        distances.Sort();
        int median=distances[distances.Count/2];
        if(distances.Count(v=>Math.Abs(v-median)<=1)<3)return null;
        // A separate text object above a bar has its own origin. Store
        // the offset relative to it, so normal dragging remains possible.
        double inset=Math.Round(median/sx+(anchorX??p.X)-p.X,3);
        double shift=Math.Abs(p.CaptionX-inset);
        if(inset is < -25 or >25||p.X+inset<0||shift>CaptionRaster.MaxShiftMm(length)||
           shift>length*CaptionRaster.MaxFraction)return null;
        return inset;
    }
}
