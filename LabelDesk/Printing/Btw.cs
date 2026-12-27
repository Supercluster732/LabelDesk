using System.Reflection;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using Microsoft.Win32;
using SkiaSharp;
namespace LabelDesk.Printing;

public record BtwRequest(Layout Layout,Values Fields,string Printer,double ExtraWidth,string Path,bool Generic,string? SampleDate=null);
public static partial class Btw
{
    public static bool Installed=>Type.GetTypeFromProgID("BarTender.Application")!=null;
    public static Task<string> ExportAsync(BtwRequest job)
    {
        var result=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker=new Thread(()=>{
            try{result.TrySetResult(Export(job));}
            catch(Exception ex){result.TrySetException(ex.GetBaseException());}
        }) {IsBackground=true,Name="LabelDesk • BTW"};
        worker.SetApartmentState(ApartmentState.STA);worker.Start();
        return result.Task;
    }
    static string F(double d)=>d.ToString("0.0000",CultureInfo.InvariantCulture);
    static string Mm(double d)=>F(d)+" mm";
    static string Components()
    {
        var standard=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Seagull","BarTender UltraLite","Toolbox","Standard Bar Codes","Common Bar Codes");
        if(Directory.Exists(standard))return standard;
        using var root=RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot,RegistryView.Registry32);
        var server=root.OpenSubKey(@"CLSID\{b9425246-4131-11d2-be48-004005a04edf}\LocalServer32")?.GetValue(null)?.ToString();
        if(server==null)throw new InvalidOperationException("未检测到 BarTender，请在安装 BarTender 2016 R2 的电脑上导出。");
        var exe=Regex.Match(server,"(?i)^\"?([^\"]+?\\.exe)").Groups[1].Value;
        return Path.Combine(Path.GetDirectoryName(exe)!,"Toolbox","Standard Bar Codes","Common Bar Codes");
    }
    private static object Call(object o,string name,params object[] args)=>Access(o,name,BindingFlags.InvokeMethod,args);
    private static object Get(object o,string name,params object[] args)=>Access(o,name,BindingFlags.GetProperty,args);
    private static void Set(object o,string name,params object[] args)=>Access(o,name,BindingFlags.SetProperty,args);
    private static object Access(object o,string name,BindingFlags flags,object[] args)=>
        o.GetType().InvokeMember(name,flags|BindingFlags.Public|BindingFlags.Instance|BindingFlags.OptionalParamBinding,null,o,args,CultureInfo.InvariantCulture)!;
    private static XElement Properties(object o)=>XElement.Parse((string)Call(o,"GetXML",true,true,3));
    private static void Change(object o,XElement xml)=>Call(o,"SetXML",xml.ToString(SaveOptions.DisableFormatting));
    private static string Data(object objects)=>(string)Call(objects,"ExportDataSourceValuesToXML");
    private static string From64(string value)=>Encoding.Unicode.GetString(Convert.FromBase64String(value));
    private static string To64(string value)=>Convert.ToBase64String(Encoding.Unicode.GetBytes(value));
    private static void Merge(object objects,Values fields)
    {
        var xml=XElement.Parse(Data(objects));
        int changed=0;
        foreach(var item in xml.Descendants("Object"))
        {
            if(!fields.TryGetValue((string?)item.Attribute("Name")??"",out var text))continue;
            item.Element("SubString")!.Element("Value")!.Value=To64(text);changed++;
        }
        if(changed!=fields.Count||!(bool)Call(objects,"ImportDataSourceValuesFromXML",xml.ToString(SaveOptions.DisableFormatting)))
            throw new InvalidDataException($"BarTender 数据源绑定不完整，已匹配 {changed}/{fields.Count}。");
    }
    private static XElement Font(Element p)
    {
        var size=p.TextMm*72/25.4;
        var family=p.Font=="Microsoft YaHei"?"微软雅黑":p.Font;
        return new("Font",new XAttribute("PointSize",F(size)),new XAttribute("FontName",family),
            new XAttribute("Height",-Math.Round(size*20)),new XAttribute("Weight",p.Bold?"700":"400"),new XAttribute("CharacterSet","16909056"));
    }
    private static string EmbeddedGraphic(Element p)
    {
        var bytes=p.Vector!=null?Symbols.Png(p.Vector,Render.Px(p.W)*2,Render.Px(p.H)*2):Convert.FromBase64String(p.Mask!);
        using var img=SKBitmap.Decode(bytes);
        return @"{\rtf1\ansi\deff0\pard\plain\fs2\sa0\sb0{\pict\pngblip\picw"+img.Width+@"\pich"+img.Height+
               @"\picwgoal"+(int)Math.Round(p.W*1440/25.4)+@"\pichgoal"+(int)Math.Round(p.H*1440/25.4)+" "+Convert.ToHexString(bytes)+"}}";
    }
    public static string Export(BtwRequest request,string? proof=null)
    {
        var t=request.Layout;
        var fields=request.Generic?t.Sample():request.Fields;
        if(request.Generic&&request.SampleDate!=null)fields["date"]=request.SampleDate;
        Library.Validate(t);
        if(!t.Approved||t.Elements.Any(p=>p.NeedsReview))throw new InvalidOperationException("请先审核并保存模板");
        var raster=Render.Make(t,fields);
        if(raster.Errors.Count>0)throw new InvalidDataException(string.Join("；",raster.Errors));
        var prog=Type.GetTypeFromProgID("BarTender.Application")??throw new InvalidOperationException("请先安装 BarTender");
        string dest=Path.GetFullPath(request.Path);
        string scratch=Path.Combine(Path.GetDirectoryName(dest)!,"LabelDesk_"+Guid.NewGuid().ToString("N")+".btw");
        object? app=null,doc=null,collection=null;string stage="启动 BarTender";
        bool ownSession=false;
        try
        {
            app=Activator.CreateInstance(prog)!;
            var edition=Get(app,"Edition")?.ToString();
            var docs=collection=Get(app,"Formats");
            if(Convert.ToInt32(Get(docs,"Count"))!=0)
                throw new InvalidOperationException("未得到单独的 BarTender 实例。为保护已打开的文档，本次导出已停止。");
            ownSession=true;
            if(Get(app,"Version").ToString()!.StartsWith("11."))
            {
                stage="2016 R2 导出";
                return Export16(request,fields,raster,app,docs,scratch,dest,proof);
            }
            string folder=Components();
            doc=Call(docs,"Add");
            stage="设置标签尺寸";
            Set(doc,"Printer",request.Printer);
            Set(doc,"MeasurementUnits",3);
            string caption=request.Generic?"通用模板 · TEST 单机号码仅作占位，请先更换":"单机标签";
            Set(doc,"Comment",$"{caption} | LabelDesk {t.Title} v{t.Revision}");
            var page=Get(doc,"PageSetup");
            void Dim(string property,double value)=>Set(page,property,3,(float)value);
            Dim("PaperWidth",t.Width+request.ExtraWidth);
            Dim("PaperHeight",t.Height);
            Dim("MarginLeft",request.ExtraWidth/2);
            Dim("MarginRight",request.ExtraWidth/2);
            Dim("MarginTop",0); Dim("MarginBottom",0);
            if(!(bool)Get(page,"Valid")||Math.Abs(Convert.ToDouble(Get(page,"LabelWidth",3))-t.Width)>.12||
               Math.Abs(Convert.ToDouble(Get(page,"LabelHeight",3))-t.Height)>.12)
                throw new InvalidDataException("BarTender 实际纸张与模板尺寸不符，请检查打印机和补偿宽度");
            var objs=Get(doc,"Objects");
            int n=0;
            Values data=new(),types=new();
            HashSet<string> created=[];
            void Add(Element p)
            {
                string text=p.Resolve(fields);
                if(p.Kind==Kind.Text&&text.Length==0)return;
                stage="建立对象 "+p.Name;
                string name=$"LD{++n:000}_"+Regex.Replace(p.Name,@"[^\w\- ]","").Trim();
                if(name.Length>46)name=name[..46];
                object o;
                if(p.Barcode)
                {
                    string component=p.Kind switch{Kind.Ean13=>"EAN-13",Kind.Qr=>"QR Code",_=>"Code 128"};
                    string file=Path.Combine(folder,component+".btc");
                    if(!File.Exists(file)||!(bool)Call(doc,"InsertComponent",file,p.X+p.W/2,p.Y+p.H/2))
                        throw new InvalidDataException("缺少 BarTender 内置组件 "+component);
                    objs=Get(doc,"Objects");
                    var newCode=XElement.Parse(Data(objs)).Descendants("Object")
                        .Where(node=>(string?)node.Attribute("Type")=="1" && (string?)node.Attribute("Origin")=="4")
                        .Select(node=>(string)node.Attribute("Name")!).Single(label=>!created.Contains(label));
                    o=Call(objs,"Find",newCode);
                }
                else o=Call(objs,"Create",p.Kind switch{Kind.Image=>9,Kind.Box=>3,Kind.Triangle=>10,_=>5});
                XElement x=Properties(o);
                void Attr(string key,object? value)=>x.SetAttributeValue(key,value);
                Attr("Name",name);
                Attr("ReferencePoint","TopLeft");
                double px=p.X,py=p.Y;
                if(p.Barcode)
                {
                    Attr("Width",null); Attr("Height",Mm(p.H));
                    var dim=x.Element("XDimension")??new XElement("XDimension");
                    dim.SetAttributeValue("Index",p.Dots-1);
                    dim.SetAttributeValue("Mils",F(p.Dots*1000.0/600));
                    dim.SetAttributeValue("Millimeters",F(Render.Mm(p.Dots)));
                    if(dim.Parent==null)x.AddFirst(dim);
                    if(p.Kind==Kind.Code128)Attr("CodeSet","B");
                    if(p.Kind!=Kind.Qr)
                    {
                        var hr=x.Element("HumanReadable")!;
                        hr.SetAttributeValue("Visibility",p.Caption?null:"None");
                        hr.SetAttributeValue("Alignment",p.Kind==Kind.Ean13?"Bar":"Left");
                        hr.SetAttributeValue("YOffset","0.1500 mm");
                        if(p.Kind==Kind.Code128&&p.Prefix.Length>0)
                            hr.SetAttributeValue("XOffset",Mm(Render.TextWidth(p.Prefix,p)+.08));
                        var hrf=hr.Descendants("Font").First();
                        hrf.ReplaceWith(Font(p));
                    }
                    data[name]=text;
                    types[name]=x.Name.LocalName;
                }
                else if(p.Kind==Kind.Text)
                {
                    x.Element("Font")!.ReplaceWith(Font(p));
                    var ink=Render.TextWidth(text,p);
                    if(p.Center)px+=Math.Max(0,(p.W-ink)*.5);
                    py+=(p.H-p.TextMm*1.2)*.5;
                    if(ink>p.W)x.Element("Font")!.SetAttributeValue("Scale",(int)Math.Floor(100*p.W/ink));
                    data[name]=text;
                }
                else if(p.Kind==Kind.Image)
                {
                    Attr("Width",Mm(p.W+1));data[name]=EmbeddedGraphic(p);
                }
                else
                {
                    Attr("Width",Mm(p.W));Attr("Height",Mm(p.H));Attr("Thickness",Mm(p.Stroke));
                }
                Attr("Position.X",Mm(px)); Attr("Position.Y",Mm(py));
                Change(o,x);
                if(Get(o,"Name").ToString()!=name)throw new InvalidDataException("BarTender 未能创建该类型的独立对象");
                created.Add(name);
                if(p.Frame)Add(new Element{Kind=Kind.Box,Name=p.Name+"边框",X=p.X,Y=p.Y,W=p.W,H=p.H,Stroke=p.Stroke});
                if(p.Kind==Kind.Code128&&p.Caption&&p.Prefix!="")
                    Add(new Element{Kind=Kind.Text,Name=p.Name+"标头",Content=p.Prefix,X=p.X,Y=p.Y+p.H+.12,W=p.W,H=p.TextMm,Font=p.Font,TextMm=p.TextMm});
            }
            foreach(var p in t.Elements)Add(p);
            stage="写入独立数据源";
            objs=Get(doc,"Objects");
            Merge(objs,data);
            stage="保存 BTW";
            Call(doc,"SaveAs",scratch,true);
            Call(doc,"Close",1);doc=null;
            stage="重开并校验 BTW";
            doc=Call(docs,"Open",scratch,false,request.Printer);
            objs=Get(doc,"Objects");
            if(Convert.ToInt32(Get(objs,"Count"))!=n)throw new InvalidDataException("重开后的对象数量不一致");
            var xml=XElement.Parse(Data(objs));
            var readBack=xml.Descendants("Object").Where(a=>a.Attribute("Name")!=null)
                .ToDictionary(a=>a.Attribute("Name")!.Value,a=>From64(a.Element("SubString")?.Element("Value")?.Value??""));
            foreach(var (key,v) in data)
            {
                if(!readBack.TryGetValue(key,out var found)||(v.StartsWith(@"{\rtf1")?!found.Contains(@"\pict"):found!=v))
                    throw new InvalidDataException("重开后内容不一致 "+key);
            }
            foreach(var (name,type) in types)
            {
                var o=Call(objs,"Find",name);
                if(Properties(o).Name!=type)throw new InvalidDataException("条码制式不一致 "+name);
            }
            if(proof!=null)
            {
                Directory.CreateDirectory(proof);
                foreach(object o in (System.Collections.IEnumerable)objs)
                    File.WriteAllText(Path.Combine(proof,Get(o,"Name")+".xml"),Properties(o).ToString());
                Call(doc,"ExportToFile",Path.GetFullPath(Path.Combine(proof,"proof.png")),"PNG",4,1,2);
            }
            Call(doc,"Close",1);doc=null;
            File.Move(scratch,dest,true);
            return $"{edition} · {n} 个独立对象已重开核对";
        }
        catch(Exception ex){throw new InvalidOperationException(stage+"失败 · "+ex.GetBaseException().Message);}
        finally
        {
            if(doc!=null)try{Call(doc,"Close",1);}catch{}
            Release(doc);Release(collection);
            if(app!=null)
            {
                if(ownSession)try{Call(app,"Quit",1);}catch{}
                Release(app);
            }
            if(File.Exists(scratch))try{File.Delete(scratch);}catch{}
        }
    }
}
