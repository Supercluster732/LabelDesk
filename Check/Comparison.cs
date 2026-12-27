using System.IO;
using System.Text;
using System.Text.Json;
using OpenCvSharp;

internal static class Comparison
{
    // Windows on the 900 x 600 rectified reference, independent of the fitted model.
    static readonly (string name,int x,int y,int right,int bottom)[] regions=[
        ("IMEI1 条码",16,20,445,90),("S/N 条码",16,115,469,183),
        ("IMEI2 条码",16,210,446,277),("EAN-13 条码",520,20,882,149),
        ("IMEI1 明文",20,90,300,114),("S/N 明文",20,183,300,209),("IMEI2 明文",20,277,300,306),
        ("商品码数字",494,149,856,176),("产品类别",500,181,668,216),("演示标识",763,177,878,216),
        ("网络版本",775,216,877,245),("品名",498,215,765,245),("容量",498,246,600,273),
        ("颜色",498,273,672,300),("型号",498,300,685,330),("CMIIT ID",498,330,790,356),
        ("执行标准",498,358,817,392),("进网许可",498,392,731,429),
        ("制造商",16,369,208,397),("产地",213,369,335,397),("地址",16,397,365,421),
        ("热线",16,421,267,445),("网址",16,445,416,470),("商城",16,470,300,494),
        ("查验网址",16,494,479,518),("销售范围",16,519,323,542),("英文末行",16,543,526,574),
        ("CCC",485,438,625,542),("环保期限 20",625,438,742,548),("合格三角",742,404,892,546),
        ("合",800,443,825,466),("格",797,466,826,493),("合格日期",772,498,855,524)
    ];
    static double[] Measure(Mat image,int i)
    {
        var r=regions[i];
        double sx=image.Width/900.0,sy=image.Height/600.0;
        int x=(int)Math.Round(r.x*sx),y=(int)Math.Round(r.y*sy);
        var rect=new Rect(x,y,(int)Math.Round(r.right*sx)-x,(int)Math.Round(r.bottom*sy)-y);
        using var patch=new Mat(image,rect);
        using var dark=patch.Threshold(image.Width==900?124:127,255,ThresholdTypes.BinaryInv);
        var box=Cv2.BoundingRect(dark);
        if(i<4)
        {
            // Measure bar width on the central band. Exclude guard extensions and digits.
            using var mid=new Mat(dark,new Rect(0,dark.Height/3,dark.Width,dark.Height/3));
            var span=Cv2.BoundingRect(mid);
            using var rows=new Mat();
            Cv2.Reduce(dark,rows,ReduceDimension.Column,ReduceTypes.Avg,MatType.CV_32F);
            rows.GetArray(out float[] values);
            int top=values.Length/2,last=top;
            double bound=values.Order().ElementAt(top)*.32;
            while(top>0&&values[top-1]>bound)top--;
            while(last<values.Length-1&&values[last+1]>bound)last++;
            box=new Rect(span.X,top,span.Width,last-top+1);
        }
        if(box.Width<1||box.Height<1)throw new InvalidDataException("Missing "+r.name);
        return [(x+box.X)/(12*sx),(y+box.Y)/(12*sy),box.Width/(12*sx),box.Height/(12*sy)];
    }
    // Compare the pattern independently of absolute paper scale and decoder.
    // Sample the centre of each module on a median row through the bar body.
    static (bool[] cells,int bars,int width,int dots) Pattern(Mat image,int id)
    {
        (int left,int top,int right,int bottom,int n,int dots)=id switch
        {
            0=>(15,33,448,82,200,4),1=>(15,131,468,174,211,4),
            2=>(15,225,449,264,200,4),_=>(522,40,882,138,95,7)
        };
        int X(int v)=>(int)Math.Round(v*image.Width/900d);
        int Y(int v)=>(int)Math.Round(v*image.Height/600d);
        var column=new byte[Y(bottom)-Y(top)];
        var levels=new double[X(right)-X(left)];
        for(int i=0;i<levels.Length;i++)
        {
            for(int j=0;j<column.Length;j++)column[j]=image.At<byte>(Y(top)+j,X(left)+i);
            Array.Sort(column);
            levels[i]=(column[(column.Length-1)/2]+column[column.Length/2])*.5;
        }
        int a=Array.FindIndex(levels,v=>v<120),b=Array.FindLastIndex(levels,v=>v<120)+1;
        if(a<0||b-a<n)throw new InvalidDataException("Unmeasurable bars");
        int bars=0;
        for(int i=a;i<b;i++)if(levels[i]<120&&(i==a||levels[i-1]>=120))bars++;
        bool[] cells=new bool[n];
        for(int i=0;i<n;i++)
        {
            double where=a+(i+.5)*(b-a)/n-.5;
            int l=(int)where;
            cells[i]=levels[l]+(where-l)*(levels[l+1]-levels[l])<128;
        }
        return (cells,bars,b-a,dots);
    }
    public static int Run()
    {
        string root=Path.GetFullPath(".work/verify");
        var images=new[]{"aligned.png","unitproof/proof.png","label.png","draft/initial.png","draft/proof.png"};
        string[] names=["照片","BTW","独立打印","自动初稿","自动初稿BTW"];
        var frames=images.Select(f=>File.ReadAllBytes(Path.Combine(root,f))).ToArray();
        var inputs=frames.Select(f=>Cv2.ImDecode(f,ImreadModes.Grayscale)).ToArray();
        var report=new List<object>();
        StringBuilder csv=new("来源,区域,照片X_mm,照片Y_mm,照片宽_mm,照片高_mm,输出X_mm,输出Y_mm,输出宽_mm,输出高_mm,中心X差_mm,中心Y差_mm,宽差_mm,高差_mm\r\n");
        static double Round(double n)=>Math.Round(n,3);
        for(int mode=1;mode<images.Length;mode++)
        {
            var items=new List<object>();var all=new List<(string name,double dx,double dy,double dw,double dh)>();
            int checkedModules=0;
            for(int i=0;i<regions.Length;i++)
            {
                string name=regions[i].name;
                var a=Measure(inputs[0],i);var b=Measure(inputs[mode],i);
                double dw=b[2]-a[2],dh=b[3]-a[3],dx=b[0]-a[0]+dw/2,dy=b[1]-a[1]+dh/2;
                all.Add((name,dx,dy,dw,dh));
                var diff=new[]{dx,dy,dw,dh};
                csv.AppendLine(names[mode]+","+name+","+string.Join(",",a.Concat(b).Concat(diff).Select(n=>Round(n).ToString(System.Globalization.CultureInfo.InvariantCulture))));
                object? pattern=null;
                if(i<4)
                {
                    var photo=Pattern(inputs[0],i);
                    var proof=Pattern(inputs[mode],i);
                    if(!photo.cells.SequenceEqual(proof.cells)||photo.bars!=proof.bars||proof.width!=proof.cells.Length*proof.dots)
                        throw new InvalidDataException(names[mode]+" "+name+" 黑白模块或宽度不符");
                    pattern=new{bars=proof.bars,modules=proof.cells.Length,dots=proof.dots};
                    checkedModules+=proof.cells.Length;
                }
                items.Add(new{name,pattern,photo=a.Select(Round),output=b.Select(Round),delta=diff.Select(Round),r=new[]{regions[i].x,regions[i].y,regions[i].right,regions[i].bottom}});
            }
            report.Add(items);
            Console.WriteLine(names[mode]+" | matched module centres "+checkedModules);
            var byError=all.OrderByDescending(r=>Math.Max(Math.Abs(r.dx),Math.Abs(r.dy))).ToList();
            Console.WriteLine(names[mode]+" | "+string.Join("  ",byError.Take(4).Select(v=>$"{v.name} ({v.dx:F3},{v.dy:F3})")));
            Console.WriteLine("bar width delta "+string.Join(" ",all.Take(4).Select(v=>$"{v.dw:F3}"))+
                " | text widths "+string.Join(", ",all.Skip(4).OrderByDescending(r=>Math.Abs(r.dw)).Take(3).Select(v=>$"{v.name} {v.dw:F3}")));
        }
        string output=Path.Combine(root,"measure");
        Directory.CreateDirectory(output);
        var site=new List<object[]>();
        foreach(int i in new[]{0,1,2,3,9,27,28,29})
        {
            var photo=Measure(inputs[0],i);var raster=Measure(inputs[2],i);var native=Measure(inputs[1],i);
            site.Add([regions[i].name,Round(photo[0]),Round(photo[1]),Round(raster[0]),Round(raster[1]),Round(native[0]),Round(native[1])]);
        }
        var calibration=File.ReadAllText("Check/现场校准.html").Replace("/*POSITIONS*/null",JsonSerializer.Serialize(site));
        File.WriteAllText(Path.Combine(output,"现场校准.html"),calibration,new UTF8Encoding(false));
        foreach(var image in inputs)image.Dispose();
        File.WriteAllText(Path.Combine(output,"定位对照.csv"),csv.ToString(),new UTF8Encoding(true));
        string page=File.ReadAllText("Check/Comparison.html");
        File.WriteAllText(Path.Combine(output,"原照与排版对照.html"),page.Replace("/*DATA*/null",JsonSerializer.Serialize(report))
            .Replace("/*IMAGES*/null",JsonSerializer.Serialize(frames.Select(f=>"data:image/png;base64,"+Convert.ToBase64String(f)))),new UTF8Encoding(false));
        return 0;
    }
}
