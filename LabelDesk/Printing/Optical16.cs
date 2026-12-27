using LabelDesk.Vision;
using OpenCvSharp;

namespace LabelDesk.Printing;

public static partial class Btw
{
    // Font metrics in 2016 are quantized to printer dots. For a newly drafted
    // text object compare its actual native ink to the workbench at 600 dpi.
    // Leave manually fitted lines, barcodes, prefix pairs and frames untouched.
    static void AlignType16(object doc,Layout layout,List<RecordWriter16.Item> items,Raster target,string png)
    {
        var lines=layout.Elements.Where(p=>p.Kind==Kind.Text&&p.NativeFit==null&&!p.Frame).ToHashSet();
        if(lines.Count==0)return;
        Call(doc,"ExportToFile",png,"PNG",4,1,2);
        using var native=Cv2.ImDecode(File.ReadAllBytes(png),ImreadModes.Grayscale);
        File.Delete(png); // Only the subsequent reopened document can supply the final proof.
        if(Math.Abs(native.Width-target.Width)>2||Math.Abs(native.Height-target.Height)>2)return;
        using var reference=target.Mat();
        var objs=Get(doc,"Objects");
        try
        {
            for(int i=0;i<items.Count;i++)
            {
                var item=items[i];var p=item.Source;
                if(!lines.Contains(p)||string.IsNullOrEmpty(item.Value))continue;
                int w=Render.Px(Math.Min(p.W,Render.TextWidth(item.Value,p)+.12));
                int h=Render.Px(Math.Min(p.H,p.TextMm*1.22));
                int x=Render.Px(p.X)+(p.Center?(Render.Px(p.W)-w)/2:0);
                int y=Render.Px(p.Y)+(Render.Px(p.H)-h)/2;
                var r=Geometry.Clip(new Rect(x,y,w,h),reference);
                if(r.Width<5||r.Height<5)continue;
                using var field=new Mat(reference,r);
                using var black=field.Threshold(127,255,ThresholdTypes.BinaryInv);
                var box=Cv2.BoundingRect(black);
                if(box.Width<5||box.Height<5)continue;
                int radius=Math.Clamp(Render.Px(p.TextMm*.23),3,10);
                const int pad=3;
                int border=radius+pad;
                var area=new Rect(r.X+box.X-border,r.Y+box.Y-border,box.Width+2*border,box.Height+2*border);
                if(Geometry.Clip(area,native)!=area)continue;
                using var original=new Mat(black,box);
                using var glyphs=new Mat();
                Cv2.CopyMakeBorder(original,glyphs,pad,pad,pad,pad,BorderTypes.Constant|BorderTypes.Isolated,Scalar.Black);
                using var print=new Mat(native,area);
                using var ink=new Mat();
                Cv2.BitwiseNot(print,ink);
                Cv2.GaussianBlur(ink,ink,new Size(7,7),1.1);
                Cv2.GaussianBlur(glyphs,glyphs,new Size(7,7),1.1);
                using var map=new Mat();
                Cv2.MatchTemplate(ink,glyphs,map,TemplateMatchModes.CCorrNormed);
                Cv2.MinMaxLoc(map,out _,out double best,out _,out Point peak);
                if(best<.77||best-map.At<float>(radius,radius)<.015)continue;
                var next=item with { X=item.X+Render.Mm(radius-peak.X),Y=item.Y+Render.Mm(radius-peak.Y) };
                var obj=Call(objs,"Find",item.Name);
                try
                {
                    Set(obj,"X",(float)next.X);
                    Set(obj,"Y",(float)next.Y);
                    items[i]=next;
                }
                finally{Release(obj);}
            }
        }
        finally{Release(objs);}
    }
}
