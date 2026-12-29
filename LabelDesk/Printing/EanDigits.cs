using SkiaSharp;
namespace LabelDesk.Printing;

// Five-column dot type. Each entry is an independent digit, so editing
// the EAN field always updates the entire human-readable line.
internal static class EanDigits
{
    static readonly int[][] Rows=
    [
        [14,17,19,21,25,17,14], [4,12,4,4,4,4,14],
        [14,17,1,6,8,16,31], [31,2,4,2,1,17,14],
        [2,6,10,18,31,2,2], [31,16,30,1,1,17,14],
        [6,8,16,30,17,17,14], [31,1,1,2,4,4,4],
        [14,17,17,14,17,17,14], [14,17,17,15,1,2,12]
    ];
    internal static bool Ink(char digit,int x,int y)=>(Rows[digit-'0'][y]&(16>>x))!=0;
    internal static double Start(int i)=>i==0?-8.8:i<7?3.55+(i-1)*7:50.75+(i-7)*7;
    internal static void Draw(SKCanvas canvas,SKPaint paint,string value,int x,int y,int h,double dots,int lead)
    {
        for(int i=0;i<13;i++)
        {
            int left=x+(int)Math.Round(Start(i)*dots)+(i==0?lead:0);
            int X(int j)=>left+(int)Math.Round(j*1.14*dots);
            int Y(int j)=>y+(int)Math.Round(j*h/7d);
            for(int j=0;j<7;j++)
            for(int k=0;k<5;k++)
                if(Ink(value[i],k,j))canvas.DrawRect(X(k),Y(j),X(k+1)-X(k),Y(j+1)-Y(j),paint);
        }
    }
}
