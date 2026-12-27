using SkiaSharp;
namespace LabelDesk.Printing;

// Curves traced from the two reference marks, in their own local coordinate systems.
// No white background: reverse contours leave the paper and underlying layers untouched.
public static class Symbols
{
    public static void Draw(SKCanvas canvas,string symbol,SKRect target,SKPaint paint)
    {
        int save=canvas.Save();
        try
        {
            canvas.Translate(target.Left,target.Top);
            if(symbol=="ccc")
            {
                canvas.Scale(target.Width/126,target.Height/95);
                using var oval=new SKPath{FillType=SKPathFillType.EvenOdd};
                oval.AddOval(new SKRect(0,0,126,95));oval.AddOval(new SKRect(3.8f,3.6f,122.2f,91.4f));
                canvas.DrawPath(oval,paint);
                using var c=SKPath.ParseSvgPathData("M56 22.5 C20.4 22.5 20.4 72.5 56 72.5 L56 65.2 C31.5 65.2 31.5 29.8 56 29.8 Z");
                for(int i=0;i<3;i++){canvas.DrawPath(c,paint);canvas.Translate(20.4f,0);}
            }
            else if(symbol=="efup20")
            {
                canvas.Scale(target.Width/108,target.Height/100);
                using var arrow=SKPath.ParseSvgPathData("M0 50 H7 C7 21.7 27.7 0 54 0 C74 0 91.3 13.9 98 34.7 L93 29.3 L84 39.3 C80.1 25.5 68.1 16.1 54 16.1 C36.1 16.1 22 30.6 22 50 H29 L14.5 66.4 Z");
                canvas.DrawPath(arrow,paint);
                canvas.Save();canvas.Translate(108,100);canvas.RotateDegrees(180);canvas.DrawPath(arrow,paint);canvas.Restore();
                using var two=SKPath.ParseSvgPathData("M31.4 43.3 V41 C31.4 34.1 34.5 30.8 41.2 30.8 C48.2 30.8 51.3 34.1 51.3 41 C51.3 47.5 47.5 52 41.1 62.8 H50.6 V69.8 H31.4 V64.7 C34.9 57.3 43.1 46.3 43.1 40.3 C43.1 37.8 42.6 36.7 41.2 36.7 C39.4 36.7 39 38.3 39 40.4 V43.3 Z");
                canvas.DrawPath(two,paint);
                using var zero=new SKPath{FillType=SKPathFillType.EvenOdd};
                zero.AddRoundRect(new SKRect(53.7f,30.8f,74.6f,70.3f),10,9.6f);
                zero.AddRoundRect(new SKRect(62.15f,36.4f,66.15f,64.6f),2,3);
                canvas.DrawPath(zero,paint);
            }
            else throw new InvalidDataException("未知的内置矢量标志");
        }
        finally{canvas.RestoreToCount(save);}
    }
    public static byte[] Png(string symbol,int width,int height)
    {
        using SKBitmap bitmap=new(width,height);
        using SKCanvas canvas=new(bitmap);
        canvas.Clear(SKColors.Transparent);
        using var paint=new SKPaint{Color=SKColors.Black,IsAntialias=true};
        Draw(canvas,symbol,SKRect.Create(width,height),paint);
        using var data=bitmap.Encode(SKEncodedImageFormat.Png,100);
        return data.ToArray();
    }
}
