using ZXing.Common;

namespace LabelDesk.Printing;

internal static class BarEdges
{
    // A long symbol may be hundreds of modules wide. Keep its two ends fixed.
    // Each interior transition can fall at either adjacent printer dot. Compare
    // paths to limit the error of each run as well as its absolute position.
    public static int[] Fit(BitMatrix pattern,double pitch)
    {
        int count=pattern.Width;
        int[] edges=new int[count+1];
        for(int i=0;i<=count;i++)edges[i]=(int)Math.Round(i*pitch);
        if(pitch==Math.Round(pitch))return edges;
        List<int> stops=[0];
        for(int i=1;i<count;i++)
            if(pattern[i,0]!=pattern[i-1,0])stops.Add(i);
        stops.Add(count);
        var cost=new double[stops.Count,2];
        var previous=new int[stops.Count,2];
        int Position(int i,int side)=>i==stops.Count-1?edges[count]:(int)Math.Floor(stops[i]*pitch)+side;
        cost[0,1]=double.PositiveInfinity;
        for(int i=1;i<stops.Count;i++)
        {
            int units=stops[i]-stops[i-1];
            for(int side=0;side<=1;side++)
            {
                int x=Position(i,side);
                double offset=x-stops[i]*pitch;
                cost[i,side]=double.PositiveInfinity;
                if(Math.Abs(offset)>=1)continue;
                for(int j=0;j<=1;j++)
                {
                    double error=x-Position(i-1,j)-units*pitch;
                    double candidate=cost[i-1,j]+error*error+.4*offset*offset;
                    if(candidate>=cost[i,side])continue;
                    cost[i,side]=candidate;
                    previous[i,side]=j;
                }
            }
        }
        int chosen=0;
        for(int i=stops.Count-1;i>0;i--)
        {
            edges[stops[i]]=Position(i,chosen);
            chosen=previous[i,chosen];
        }
        return edges;
    }
}
