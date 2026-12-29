using OpenCvSharp;
using SkiaSharp;

namespace LabelDesk.Printing;

// Fit the human-readable line independently of the barcode geometry.
// Measure each new value, since even equal-length serial numbers need not have
// equal ink widths. Never move the original last, top or bottom ink pixel.
internal static class CaptionRaster
{
    internal const double MaxFraction=.04;
    internal static double MaxShiftMm(double length)=>Math.Clamp(length*.03,.6,1.2);
    public static bool Draw(SKCanvas page,string text,SKFont font,SKPaint paint,SKRect bounds,
        float drawX,float baseline,int x,int y,int target)
    {
        if(bounds.Width is <12 or >3200 || bounds.Height>1200)return false;
        int limit=Render.Px(MaxShiftMm(Render.Mm(bounds.Width)));
        int pad=limit+5;
        using var bitmap=new SKBitmap((int)Math.Ceiling(bounds.Width)+2*pad,
            (int)Math.Ceiling(font.Size)+2*pad,SKColorType.Gray8,SKAlphaType.Opaque);
        using var probe=new SKCanvas(bitmap);
        probe.Translate(pad-x,pad-y);
        using var raw=Mat.FromPixelData(bitmap.Height,bitmap.Width,MatType.CV_8UC1,bitmap.GetPixels(),bitmap.RowBytes);
        using var mask=new Mat();
        void Paint(SKCanvas canvas,float scale,float shift)
        {
            canvas.Save();
            canvas.Translate(shift,0);
            canvas.Scale(scale,1,drawX+bounds.Right,baseline);
            canvas.DrawText(text,drawX,baseline,SKTextAlign.Left,font,paint);
            canvas.Restore();
        }
        Rect Ink()
        {
            probe.Flush();
            Cv2.Threshold(raw,mask,Render.InkLimit-1,255,ThresholdTypes.BinaryInv);
            return Cv2.BoundingRect(mask);
        }
        probe.Clear(SKColors.White);
        Paint(probe,1,0);
        var before=Ink();
        int delta=before.X-pad+x-target;
        if(delta==0||Math.Abs(delta)>limit||Math.Abs(delta)>before.Width*MaxFraction)return false;
        // Quantisation of glyphs can move a boundary by a dot. Try nearby
        // fractional advances and compensate rounding at the right edge.
        ReadOnlySpan<float> phases=[0,-.25f,.25f,.5f];
        ReadOnlySpan<float> nudges=[0,-.5f,.5f,-1,1];
        foreach(float nudge in nudges)
        foreach(float phase in phases)
        {
            float scale=1+(delta+nudge)/bounds.Width;
            if(Math.Abs(scale-1)>MaxFraction)continue;
            probe.Clear(SKColors.White);
            Paint(probe,scale,phase);
            var after=Ink();
            if(after.Width!=before.Width+delta||after.Y!=before.Y||after.Height!=before.Height)continue;
            Paint(page,scale,phase+(before.Right-after.Right));
            return true;
        }
        // Some fonts change their vertical raster at every nearby scale.
        // Move whole glyphs by integral dots instead, retaining the original
        // subpixel phase and silhouette of each glyph, including the last.
        var positions=font.GetGlyphPositions(text,SKPoint.Empty);
        if(positions.Length<2||positions[^1].X<=0)return false;
        for(int i=0;i<positions.Length;i++)
            positions[i].X-=MathF.Round(delta*(1-positions[i].X/positions[^1].X));
        using var run=SKTextBlob.CreatePositioned(text,font,positions);
        probe.Clear(SKColors.White);
        probe.DrawText(run,drawX,baseline,paint);
        var spaced=Ink();
        if(spaced.X!=before.X-delta||spaced.Right!=before.Right||
           spaced.Y!=before.Y||spaced.Height!=before.Height)return false;
        page.DrawText(run,drawX,baseline,paint);
        return true;
    }
}
