using System.Runtime.InteropServices;
using System.Xml.Linq;
using OpenCvSharp;
using LabelDesk.Vision;

namespace LabelDesk.Printing;

public static partial class Btw
{
    static void Release(object? obj)
    {
        if(obj!=null && Marshal.IsComObject(obj))Marshal.ReleaseComObject(obj);
    }
    static void InDocument(object docs,string path,string printer,Action<object> action)
    {
        var doc=Call(docs,"Open",path,false,printer);
        try
        {
            Set(doc,"MeasurementUnits",3);
            action(doc);
        }
        finally
        {
            try{Call(doc,"Close",1);}finally{Release(doc);}
        }
    }
    static void Page16(object doc,BtwRequest job,bool set)
    {
        var p=Get(doc,"PageSetup");
        var t=job.Layout;
        try
        {
            void Dim(string property,double value)=>Set(p,property,3,(float)value);
            if(set)
            {
                Dim("PaperWidth",t.Width+job.ExtraWidth);
                Dim("PaperHeight",t.Height);
                Dim("MarginLeft",job.ExtraWidth/2);Dim("MarginRight",job.ExtraWidth/2);
                Dim("MarginTop",0);Dim("MarginBottom",0);
            }
            double w=Convert.ToDouble(Get(p,"LabelWidth",3)),h=Convert.ToDouble(Get(p,"LabelHeight",3));
            if(!(bool)Get(p,"Valid")||Math.Abs(w-t.Width)>.12||Math.Abs(h-t.Height)>.12)
                throw new InvalidDataException($"标签尺寸为 {w:0.##} × {h:0.##} mm，与 {t.Size} 不符，请检查驱动和纸宽补偿。");
        }
        finally{Release(p);}
    }
    static void VerifyObjects(object doc,List<RecordWriter16.Item> items)
    {
        object objs=Get(doc,"Objects");
        try
        {
            if(Convert.ToInt32(Get(objs,"Count"))!=items.Count)throw new InvalidDataException("独立对象数量异常");
            var xml=XElement.Parse(Data(objs));
            var fields=xml.Descendants("Object").Where(x=>((string?)x.Attribute("Name"))?.StartsWith("LD")==true)
                .ToDictionary(x=>(string)x.Attribute("Name")!,x=>From64(x.Element("SubString")?.Element("Value")?.Value??""));
            foreach(var item in items)
            {
                var p=item.Source;
                if(item.Value!=null&&fields.GetValueOrDefault(item.Name)!=item.Value)
                    throw new InvalidDataException(item.Name+" 的数据源重开后与输入不符");
                object obj=Call(objs,"Find",item.Name);
                try
                {
                    double Num(string prop)=>Convert.ToDouble(Get(obj,prop));
                    if(Num("Type")!=item.Type||Math.Abs(Num("X")-item.X)>.08||Math.Abs(Num("Y")-item.Y)>.08)
                        throw new InvalidDataException(item.Name+" 的类型或位置在保存后改变");
                    if(p.Kind==Kind.Text||p.Barcode&&p.Caption&&p.Kind!=Kind.Qr)
                    {
                        var family=Get(obj,"FontName").ToString();
                        if(!StringComparer.OrdinalIgnoreCase.Equals(family,RecordWriter16.Family(p.Font))&&
                           !StringComparer.OrdinalIgnoreCase.Equals(family,p.Font))
                            throw new InvalidDataException(item.Name+" 的字体被替换为 "+family);
                    }
                    if(p.Kind==Kind.Image && (Math.Abs(Num("Width")-p.W)>.09||Math.Abs(Num("Height")-p.H)>.09))
                        throw new InvalidDataException(item.Name+" 的图标尺寸不符");
                }
                finally{Release(obj);}
            }
        }
        finally{Release(objs);}
    }
    internal static int CheckNativeRaster(Layout t,Values values,string png)
    {
        using var img=Cv2.ImDecode(File.ReadAllBytes(png),ImreadModes.Grayscale);
        if(Math.Abs(img.Width-Render.Px(t.Width))>2||Math.Abs(img.Height-Render.Px(t.Height))>2)
            throw new InvalidDataException($"BarTender 输出 {img.Width} × {img.Height} 点，请检查 TX610 驱动、600 dpi 和纸张设置。");
        int count=0;
        foreach(var p in t.Elements.Where(e=>e.Barcode))
        {
            string expected=p.Resolve(values);
            bool qr=p.Kind==Kind.Qr,ean=p.Kind==Kind.Ean13;
            int x=Render.Px(p.X),y=Render.Px(p.Y),d=p.Dots;
            int left=(qr?4:ean?11:10)*d,right=(qr?4:ean?7:10)*d;
            int w=Codecs.Encode(p.Kind,expected).Width*d,h=qr?w:Render.Px(p.H);
            int space=qr?4*d:0;
            // Read the actual native image with the expected quiet zones. Exclude
            // text and EAN guard extensions, allowing for mil-to-dot rounding.
            int trim=qr?0:Math.Min(3,h/5);
            var box=new Rect(x-left,y-space+trim,w+left+right,h+2*space-2*trim);
            using var part=new Mat(img,Geometry.Clip(box,img));
            var result=Codecs.Decode(part,qr,false);
            var actual=result?.BarcodeFormat==ZXing.BarcodeFormat.UPC_A?"0"+result.Text:result?.Text;
            if(actual!=expected)
                throw new InvalidDataException(p.Name+" 在 BTW 中回读失败，请检查位置、模块点数和静区。");
            using var black=part.Threshold(127,255,ThresholdTypes.BinaryInv);
            var ink=Cv2.BoundingRect(black);
            if(Math.Abs(ink.X-left)>2||Math.Abs(ink.Width-w)>2||qr&&(Math.Abs(ink.Y-space)>2||Math.Abs(ink.Height-h)>2))
                throw new InvalidDataException(p.Name+" 在 BTW 中的条宽、位置或静区与点阵不符。");
            count++;
        }
        return count;
    }

    static string Export16(BtwRequest job,Values values,Raster raster,object app,object docs,string scratch,string dest,string? proof)
    {
        string seed=scratch+".base.btw",png=scratch+".png";
        object? reader=null,formats=null;
        bool ownReader=false;
        var writer=new RecordWriter16();
        string stage="建立 2016 对象";
        try
        {
            writer.Write(seed,job.Layout,values);
            stage="原生保存";
            InDocument(docs,seed,job.Printer,doc=>{
                Set(doc,"Comment",(job.Generic?"TEST 测试占位 · 请更换单机号码和日期 · ":"单机 · ")+job.Layout.Display);
                Page16(doc,job,true);
                AlignType16(doc,job.Layout,writer.Items,raster,png);
                Call(doc,"SaveAs",scratch,true);
            });
            // The 2016 R2 ActiveX server can fail on a second Open after a SaveAs.
            // Always verify on an independent, initially empty server instance.
            stage="重开核对";
            reader=Activator.CreateInstance(Type.GetTypeFromProgID("BarTender.Application")!)!;
            formats=Get(reader,"Formats");
            if(Equals(Get(reader,"ProcessId"),Get(app,"ProcessId"))||Convert.ToInt32(Get(formats,"Count"))!=0)
                throw new InvalidOperationException("第二个独立校验实例不可用，已保留原文件。");
            ownReader=true;
            InDocument(formats,scratch,job.Printer,doc=>{
                Page16(doc,job,false);
                VerifyObjects(doc,writer.Items);
                Call(doc,"ExportToFile",png,"PNG",4,1,2);
            });
            stage="原生图像回读";
            int count=CheckNativeRaster(job.Layout,values,png);
            if(proof!=null)
            {
                Directory.CreateDirectory(proof);
                File.Copy(png,Path.Combine(proof,"proof.png"),true);
            }
            stage="写入目标文件";
            File.Move(scratch,dest,true);
            return $"2016 R2 · {writer.Items.Count} 个独立对象已重开核对，{count} 个条码回读通过。";
        }
        catch(Exception ex){throw new InvalidDataException(stage+" · "+ex.GetBaseException().Message);}
        finally
        {
            Release(formats);
            if(ownReader)try{Call(reader!,"Quit",1);}catch{}
            Release(reader);
            foreach(var file in new[]{seed,png})try{File.Delete(file);}catch(IOException){}
        }
    }
}
