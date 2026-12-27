using System.Buffers.Binary;
using System.IO.Compression;
using SkiaSharp;

namespace LabelDesk.Printing;

// We control the styles, object order and field widths. This writer never parses a
// supplied BTW. 2016 R2 opens the intermediate document, renders and saves it.
internal sealed class RecordWriter16
{
    internal sealed record Item(string Name,Element Source,int Type,double X,double Y,string? Value);
    public readonly List<Item> Items=[];
    readonly List<ushort> refs=[];
    readonly Dictionary<string,ushort> classes=[];
    readonly MemoryStream buffer=new();
    readonly BinaryWriter objects;
    int next=13; // First free archive reference after the fixed page setup.
    public RecordWriter16()=>objects=new BinaryWriter(buffer,Encoding.Unicode,true);

    static readonly Dictionary<string,byte[]> styles=Styles();
    static Dictionary<string,byte[]> Styles()
    {
        using var source=typeof(RecordWriter16).Assembly.GetManifestResourceStream("Objects16.ld16")!;
        using var zip=new ZipArchive(source,ZipArchiveMode.Read);
        return zip.Entries.ToDictionary(e=>e.Name,e=>{
            using var stream=e.Open();
            byte[] data=new byte[e.Length];
            stream.ReadExactly(data);
            return data;
        });
    }

    static int Mil(double mm)=>(int)Math.Round(mm/.0254);
    static void Put(byte[] b,int i,int n)=>BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(i),n);
    static void Ref(byte[] b,int i,int n)=>BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(i),checked((ushort)n));
    static void Field(BinaryWriter writer,string value)
    {
        writer.Write((ushort)0xfeff);
        writer.Write((byte)255);
        if(value.Length<255)writer.Write((byte)value.Length);
        else{writer.Write((byte)255);writer.Write(checked((ushort)value.Length));}
        writer.Write(Encoding.Unicode.GetBytes(value));
    }
    static void Class(BinaryWriter writer,string name)
    {
        writer.Write((ushort)0xffff);
        writer.Write((ushort)1);
        writer.Write(checked((ushort)name.Length));
        writer.Write(Encoding.ASCII.GetBytes(name));
    }
    void TypeTag(string name)
    {
        if(classes.TryGetValue(name,out var tag))objects.Write((ushort)(0x8000+tag));
        else
        {
            classes.Add(name,checked((ushort)next++));
            Class(objects,name);
        }
    }
    void Add(string type,int count,Item item)
    {
        TypeTag(type);
        refs.Add(checked((ushort)next));
        next+=count;
        Items.Add(item);
    }
    string Name(string name)
    {
        var suffix=Regex.Replace(name,@"[^\w\- ]","").Trim();
        return $"LD{Items.Count+1:000}_"+suffix[..Math.Min(34,suffix.Length)];
    }
    static byte[] Body(string key,Item item,params int[] dataSources)
    {
        byte[] b=(byte[])styles[key].Clone();
        Put(b,0,Mil(item.X));Put(b,4,Mil(item.Y));
        foreach(int id in dataSources)Guid.NewGuid().TryWriteBytes(b.AsSpan(id,16));
        return b;
    }

    // Names and data are written exactly once. No search/replace within input strings.
    void WriteFields(byte[] b,Item item,int at,int valueAt=0)
    {
        objects.Write(b,0,at);
        Field(objects,item.Name);
        int start=at+4+2*b[at+3];
        if(valueAt!=0)
        {
            objects.Write(b,start,valueAt-start);
            Field(objects,item.Value!);
            start=valueAt+4;
        }
        objects.Write(b,start,b.Length-start);
    }
    internal static string Family(string font)=>font switch{
        "Microsoft YaHei"=>"微软雅黑","HarmonyOS Sans SC"=>"鸿蒙黑体","SimHei"=>"黑体","SimSun"=>"宋体",_=>font
    };
    static void Font(byte[] b,int box,Element p,double scale)
    {
        int offset=box-181;
        string family=Family(p.Font);
        if(family.Length is 0 or >31||family.Any(char.IsControl))
            throw new InvalidDataException(p.Name+" 的字体名称无法用于 2016 R2");
        int size=-(int)Math.Round((p.TextMm+(p.NativeFit?.Size??0))*1440/25.4);
        Put(b,offset,size);Put(b,offset+4,size);Put(b,offset+20,p.Bold?700:400);
        b.AsSpan(offset+32,64).Clear();
        Encoding.Unicode.GetBytes(family,b.AsSpan(offset+32,64));
        Put(b,offset+105,(int)Math.Round(scale*1000));
    }
    internal static (double X,double Y,double Scale) TextOrigin(Element p,string value)
    {
        double width=Render.TextWidth(value,p);
        double inset=p.Frame?p.Stroke+.04:0;
        double scale=Math.Clamp((p.W-2*inset)/Math.Max(width,.01),.88,1);
        var x=p.X+(p.Center?Math.Max(0,(p.W-width*scale)*.5):inset);
        var y=p.Y+(p.H-1.12*p.TextMm)*.5;
        return (x,y,scale);
    }
    void Text(Element p,string value)
    {
        var (x,y,scale)=TextOrigin(p,value);
        var item=new Item(Name(p.Name),p,5,x+(p.NativeFit?.X??0),y+(p.NativeFit?.Y??0),value);
        Add("TextData",6,item);
        byte[] b=Body("text",item,855);
        Font(b,1697,p,scale);
        WriteFields(b,item,125,1365);
    }
    // 2016 rounds the em to a device pixel and each glyph advance to a dot.
    // Keep the centre of the visible caption in place when that accumulates
    // over a run of digits. The barcode is still generated at whole modules.
    static double CaptionOrigin(Element p,string value)
    {
        var face=Render.Face(p.Font,p.Bold);
        double step=Math.Round(p.TextMm*1440/25.4);
        float dots=(float)Math.Round(step*Render.Dpi/1440,MidpointRounding.AwayFromZero);
        using var native=new SKFont(face,dots){LinearMetrics=true,Hinting=SKFontHinting.None};
        using var target=new SKFont(face,(float)(p.TextMm*Render.Scale))
            {Subpixel=true,LinearMetrics=true,Hinting=SKFontHinting.None,Edging=SKFontEdging.Antialias};
        using var paint=new SKPaint{IsAntialias=true};
        target.MeasureText(p.Prefix+value,out var bounds,paint);
        double length=native.GetGlyphWidths(value).Sum(a=>Math.Round(a,MidpointRounding.AwayFromZero));
        double correction=(target.MeasureText(value)-length)*.5-bounds.Left;
        return Math.Clamp(Render.Mm(correction),-.45,.45);
    }
    void Code(Element p,string value)
    {
        bool ean=p.Kind==Kind.Ean13, qr=p.Kind==Kind.Qr;
        if(!qr&&!ean&&p.Caption&&p.NativeFit==null)
        {
            p=p.Copy();
            p.NativeFit=new(CaptionOrigin(p,value),0,0);
        }
        var item=new Item(Name(p.Name),p,4,p.X,p.Y,value);
        Add(ean?"BcEAN13Data":qr?"BcQrcodeData":"BcC128Data",15,item);
        byte[] b=ean?Body("ean13",item,947,2319,4137):Body("code128",item,995,2367,4185);
        int box=ean?3169:3217;
        int dimension=box-1687;
        Put(b,dimension,(int)Math.Round(p.Dots*100000.0/Render.Dpi));
        Put(b,dimension+6,Mil(p.H));
        b[box+117]=(byte)(p.Caption&&!qr?0:1);
        if(qr)
        {
            // QR Model 2, automatic version. A data source stays editable as a barcode.
            int offset=b.Length-10;
            Array.Resize(ref b,offset+30);
            b.AsSpan(offset).Clear();
            Ref(b,offset+6,65535);Ref(b,offset+8,9);Ref(b,offset+10,1);
            Put(b,offset+16,932);Put(b,offset+24,2);Ref(b,offset+28,65535);
        }
        else if(p.Caption)
        {
            Font(b,box,p,1);
            if(!ean)
            {
                // Only the literal field title is separate. The numeric portion is
                // BarTender's human-readable field bound to the barcode itself.
                double shift=p.Prefix.Length==0?0:Render.TextWidth(p.Prefix,p);
                Put(b,box+119,Mil(shift+p.CaptionX+(p.NativeFit?.X??0)));
                Put(b,box+123,Mil(p.TextMm*.19+p.CaptionY+(p.NativeFit?.Y??0)));
            }
        }
        WriteFields(b,item,ean?125:173,ean?1457:1505);
        if(!ean&&!qr&&p.Caption&&p.Prefix.Length>0)
        {
            var prefix=p.Copy();
            prefix.Kind=Kind.Text;prefix.Name+="标头";prefix.Content=p.Prefix;
            prefix.X+=p.CaptionX;
            prefix.Y+=p.H+.12+p.CaptionY;prefix.H=p.TextMm;
            prefix.Frame=prefix.Center=false;
            Text(prefix,prefix.Content);
        }
    }
    void Shape(Element p)
    {
        bool triangle=p.Kind==Kind.Triangle;
        double w=p.W-p.Stroke,h=p.H-p.Stroke,anchor=p.Y+p.H/2;
        if(triangle)
        {
            // BarTender uses mitred corners. Inset each side by half a stroke
            // perpendicular to the side so the outer tips land on the frame.
            double angle=Math.Atan2(2*p.H,p.W);
            double apex=p.Stroke/(2*Math.Cos(angle));
            w=p.W-p.Stroke/Math.Tan(angle/2);
            h=p.H-apex-p.Stroke*.5;
            anchor+=(apex-p.Stroke*.5)*.5;
        }
        var item=new Item(Name(p.Name),p,triangle?10:3,p.X+p.W/2,anchor,null);
        Add(triangle?"ShapeData":"BoxData",1,item);
        var b=Body(triangle?"triangle":"box",item);
        int off=triangle?215:175;
        Put(b,off,Math.Max(1,Mil(h)));
        Put(b,off+4,Math.Max(1,Mil(w)));
        Put(b,triangle?230:184,Math.Max(1,Mil(p.Stroke)));
        WriteFields(b,item,143);
    }

    // BarTender stores a CRC-32 for each embedded PNG image.
    static uint ImageCrc(byte[] image)
    {
        uint x=uint.MaxValue;
        foreach(byte v in image)
        {
            x^=v;
            for(int i=0;i<8;i++)x=(x&1)==0?x>>1:(x>>1)^0xedb88320u;
        }
        return ~x;
    }
    void Picture(Element p)
    {
        var item=new Item(Name(p.Name),p,6,p.X,p.Y+p.H/2,null);
        Add("PictureData",6,item);
        byte[] b=Body("picture",item,859);
        // Use the chosen frame as the intrinsic aspect ratio too. Reusing the
        // seed's original dimensions silently narrows other symbols on export.
        var placement=(byte[])styles["placement"].Clone();
        Put(placement,44,Mil(p.H));Put(placement,48,Mil(p.W));
        int w=Math.Clamp(Render.Px(p.W)*2,1,3200),h=Math.Clamp(Render.Px(p.H)*2,1,3200);
        byte[] png;
        if(p.Vector!=null)png=Symbols.Png(p.Vector,w,h);
        else
        {
            using var img=SKBitmap.Decode(Convert.FromBase64String(p.Mask!));
            using var target=new SKBitmap(w,h);
            using var c=new SKCanvas(target);
            c.Clear(SKColors.Transparent);
            c.DrawBitmap(img,SKRect.Create(0,0,w,h));
            using var data=target.Encode(SKEncodedImageFormat.Png,100);
            png=data.ToArray();
        }
        Put(b,b.Length-16,(int)Math.Round(w*1000.0/144));
        Put(b,b.Length-12,(int)Math.Round(h*1000.0/144));
        WriteFields(b,item,131);
        string file="LD"+Items.Count.ToString("000",CultureInfo.InvariantCulture);
        Field(objects,file+".png");
        objects.Write(placement);
        TypeTag("ImageHandle");next++;
        TypeTag("ImageHandleRef");next++;
        objects.Write(styles["handle"]);
        Field(objects,file+".tmp");
        Field(objects,".png");
        objects.Write(png.Length);objects.Write(png);
        byte[] end=(byte[])styles["endPicture"].Clone();
        Put(end,10,unchecked((int)ImageCrc(png)));
        objects.Write(end);
    }
    public void Write(string path,Layout layout,Values values)
    {
        foreach(var p in layout.Elements)
        {
            string value=p.Resolve(values);
            if(p.Kind==Kind.Text && value.Length==0)continue;
            if(value.Length>8192 || value.Any(char.IsControl))
                throw new InvalidDataException(p.Name+" 内容过长或含有控制符");
            if(p.Frame&&p.Kind!=Kind.Box)
                Shape(new Element{Kind=Kind.Box,Name=p.Name+"边框",X=p.X,Y=p.Y,W=p.W,H=p.H,Stroke=p.Stroke});
            if(p.Barcode)Code(p,value);
            else if(p.Kind==Kind.Text)Text(p,value);
            else if(p.Kind==Kind.Image)Picture(p);
            else Shape(p);
        }
        if(Items.Count==0)throw new InvalidDataException("没有可输出的对象");
        using var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        file.Write(styles["prefix"]);
        using var zip=new ZLibStream(file,CompressionLevel.Fastest);
        using var writer=new BinaryWriter(zip,Encoding.Unicode);
        writer.Write(styles["header"]);
        writer.Write(checked((ushort)refs.Count));
        objects.Flush();buffer.Position=0;buffer.CopyTo(zip);
        writer.Write(checked((ushort)refs.Count));
        foreach(var index in refs)writer.Write(index);
        var tail=(byte[])styles["tail"].Clone();
        Ref(tail,3638,next+1);Ref(tail,4146,next+13);Ref(tail,6402,0x8000+next+18);
        writer.Write(tail);
        objects.Dispose();buffer.Dispose();
    }
}
