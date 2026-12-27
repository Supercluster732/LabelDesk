using System.ComponentModel;
using System.Runtime.InteropServices;
using OpenCvSharp;
using SkiaSharp;
namespace LabelDesk.Printing;

public sealed class PrinterSettings
{
    public string Queue {get;set;}="TSC TX610";
    public double ExtraWidth {get;set;}=2.6;
    public double OffsetX {get;set;}
    public double OffsetY {get;set;}
    public bool Rotate {get;set;}
    // Device-specific gap, speed and darkness are configured by the manufacturer's own property sheet.
    public byte[]? Mode {get;set;}
    public string? DriverToken {get;set;}
    public static PrinterSettings Load(string path)
    {
        if(!File.Exists(path))return new();
        try{return JsonSerializer.Deserialize<PrinterSettings>(File.ReadAllText(path))??new();}
        catch{return new();}
    }
}

public record QueueInfo(string Name,string Driver,string Port)
{
    public bool ToFile=>Port.Equals("FILE:",StringComparison.OrdinalIgnoreCase)||Port.Contains("PORTPROMPT",StringComparison.OrdinalIgnoreCase);
    public override string ToString()=>Name+"   ·   "+Port;
}

public sealed class WindowsPrinter : IDisposable
{
    [DllImport("winspool.drv",SetLastError=true,CharSet=CharSet.Unicode)]static extern bool OpenPrinter(string printer,out IntPtr handle,IntPtr defaults);
    [DllImport("winspool.drv",SetLastError=true)]static extern bool ClosePrinter(IntPtr handle);
    [DllImport("winspool.drv",SetLastError=true,CharSet=CharSet.Unicode)]static extern bool EnumPrinters(int flags,string? name,int level,IntPtr info,int size,out int needed,out int returned);
    [DllImport("winspool.drv",SetLastError=true,CharSet=CharSet.Unicode)]static extern bool GetPrinter(IntPtr handle,int level,IntPtr info,int size,out int needed);
    [DllImport("winspool.drv",SetLastError=true,CharSet=CharSet.Unicode)]static extern int DocumentProperties(IntPtr hwnd,IntPtr handle,string name,IntPtr output,IntPtr input,int flags);
    [DllImport("gdi32.dll",SetLastError=true,CharSet=CharSet.Unicode)]static extern IntPtr CreateDC(string driver,string device,string? output,IntPtr init);
    [DllImport("gdi32.dll")]static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")]static extern int GetDeviceCaps(IntPtr dc,int index);
    [DllImport("gdi32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern int StartDoc(IntPtr dc,ref DocInfo doc);
    [DllImport("gdi32.dll",SetLastError=true)]static extern int StartPage(IntPtr dc);
    [DllImport("gdi32.dll",SetLastError=true)]static extern int EndPage(IntPtr dc);
    [DllImport("gdi32.dll",SetLastError=true)]static extern int EndDoc(IntPtr dc);
    [DllImport("gdi32.dll")]static extern int AbortDoc(IntPtr dc);
    [DllImport("gdi32.dll",SetLastError=true)]static extern int SetDIBitsToDevice(IntPtr dc,int x,int y,int width,int height,int srcX,int srcY,int start,int lines,byte[] bits,byte[] info,uint use);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct DocInfo { public int size;public string name;public string? output;public string? type;public uint flags; }
    private IntPtr dc;
    public readonly QueueInfo Queue;
    public readonly int W,H,PaperW,PaperH,OriginX,OriginY,Left,Top;
    readonly bool upsideDown;
    readonly int rasterW,rasterH;
    public string Description=>$"600 dpi · 页面 {PaperW} × {PaperH} 点 · 可印 {W} × {H} 点 · 原点 {OriginX}, {OriginY}";
    static void Require(bool good,string operation)
    {
        if(!good)throw new Win32Exception(Marshal.GetLastWin32Error(),operation+"失败 · "+new Win32Exception(Marshal.GetLastWin32Error()).Message);
    }
    public static QueueInfo Details(string name)
    {
        Require(OpenPrinter(name,out var handle,0),"打开打印队列");
        try
        {
            GetPrinter(handle,2,0,0,out int size);
            if(size<=0)throw new InvalidDataException("获取打印队列失败");
            var buffer=Marshal.AllocHGlobal(size);
            try
            {
                Require(GetPrinter(handle,2,buffer,size,out _),"读取打印机属性");
                string Field(int idx)=>Marshal.PtrToStringUni(Marshal.ReadIntPtr(buffer,IntPtr.Size*idx))??"";
                return new(Field(1),Field(4),Field(3));
            }
            finally{Marshal.FreeHGlobal(buffer);}
        }finally{ClosePrinter(handle);}
    }
    public static List<QueueInfo> Queues()
    {
        EnumPrinters(6,null,4,0,0,out var needed,out _);
        List<QueueInfo> choices=[];
        if(needed==0)return choices;
        var buffer=Marshal.AllocHGlobal(needed);
        try
        {
            Require(EnumPrinters(6,null,4,buffer,needed,out _,out int n),"列举打印机");
            for(int i=0;i<n;i++)
            {
                string? name=Marshal.PtrToStringUni(Marshal.ReadIntPtr(buffer,i*IntPtr.Size*3));
                if(string.IsNullOrEmpty(name))continue;
                try
                {
                    var q=Details(name);
                    if(q.Driver.Contains("TX610",StringComparison.OrdinalIgnoreCase))choices.Add(q);
                }
                catch(Win32Exception){}
            }
        }
        finally{Marshal.FreeHGlobal(buffer);}
        return choices;
    }
    static string Token(IntPtr p,int size,string queue)=>queue+"|"+size+"|"+Marshal.ReadInt32(p,64);
    static bool Configure(PrinterSettings s,double w,double h,IntPtr parent,Action<IntPtr> action)
    {
        if(s.ExtraWidth is <0 or >15||Math.Abs(s.OffsetX)>20||Math.Abs(s.OffsetY)>20||!double.IsFinite(s.OffsetX+s.OffsetY+s.ExtraWidth))
            throw new InvalidDataException("纸宽补偿须为 0–15 mm，偏移须在 ±20 mm 内");
        Require(OpenPrinter(s.Queue,out var handle,0),"打开队列");
        try
        {
            int size=DocumentProperties(0,handle,s.Queue,0,0,0);
            if(size<220||size>2_000_000)throw new InvalidDataException("无法读取驱动 DEVMODE");
            IntPtr mode=Marshal.AllocHGlobal(size);
            try
            {
                Require(DocumentProperties(0,handle,s.Queue,mode,0,2)==1,"读取驱动配置");
                string token=Token(mode,size,s.Queue);
                if(s.Mode?.Length==size && s.DriverToken==token && BitConverter.ToUInt16(s.Mode,68)+BitConverter.ToUInt16(s.Mode,70)==size)
                    Marshal.Copy(s.Mode,0,mode,size);
                int fields=Marshal.ReadInt32(mode,72);
                Marshal.WriteInt32(mode,72,(fields|0x010F)&~0x10000); // custom paper, one portrait copy
                Marshal.WriteInt16(mode,76,1);Marshal.WriteInt16(mode,78,256);
                Marshal.WriteInt16(mode,80,checked((short)Math.Round(h*10)));
                Marshal.WriteInt16(mode,82,checked((short)Math.Round((w+s.ExtraWidth)*10)));
                Marshal.WriteInt16(mode,86,1);
                int result=DocumentProperties(parent,handle,s.Queue,mode,mode,parent==0?10:14);
                if(result==2)return false;
                Require(result==1,"应用纸张设置");
                if(parent!=0){
                    s.DriverToken=token;s.Mode=new byte[size];Marshal.Copy(mode,s.Mode,0,size);
                }
                action(mode);
                return true;
            }
            finally{Marshal.FreeHGlobal(mode);}
        }
        finally{ClosePrinter(handle);}
    }
    public static bool DriverDialog(PrinterSettings s,double width,double height,IntPtr owner)
        =>Configure(s,width,height,owner,_=>{});
    public WindowsPrinter(PrinterSettings settings,double width,double height)
    {
        Queue=Details(settings.Queue);
        if(!Queue.Driver.Contains("TX610",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("请选择 TX610 驱动对应的打印机");
        if(!Configure(settings,width,height,0,p=>dc=CreateDC("WINSPOOL",settings.Queue,null,p)))throw new InvalidOperationException("打印设置取消");
        Require(dc!=0,"创建打印上下文");
        try
        {
            int Caps(int id)=>GetDeviceCaps(dc,id);
            W=Caps(8);H=Caps(10);PaperW=Caps(110);PaperH=Caps(111);OriginX=Caps(112);OriginY=Caps(113);
            rasterW=Render.Px(width);rasterH=Render.Px(height);
            if(Caps(88)!=600||Caps(90)!=600)throw new InvalidOperationException("当前队列的分辨率不是 600 dpi");
            if(Math.Abs(PaperW-Render.Px(width+settings.ExtraWidth))>4||Math.Abs(PaperH-rasterH)>4)
                throw new InvalidOperationException("驱动未接受当前纸张尺寸，请核对纸张和方向。");
            Left=(int)Math.Round((PaperW-rasterW)/2d)-OriginX+Render.Px(settings.OffsetX);
            Top=Render.Px(settings.OffsetY)-OriginY;
            upsideDown=settings.Rotate;
        }
        catch{Dispose();throw;}
    }
    public void Dispose(){if(dc!=0){DeleteDC(dc);dc=0;}}
    public void Validate(Raster r)
    {
        if(r.Errors.Count>0)throw new InvalidDataException(string.Join("；",r.Errors));
        if(r.Width!=rasterW||r.Height!=rasterH)throw new InvalidDataException("标签尺寸与当前打印作业不匹配");
        Rect ink=r.Ink();
        if(ink.Width==0)throw new InvalidDataException("标签为空");
        int x=Left+(upsideDown?r.Width-ink.Right:ink.X),y=Top+(upsideDown?r.Height-ink.Bottom:ink.Y);
        if(x<0||y<0||x+ink.Width>W||y+ink.Height>H)throw new InvalidDataException("纸宽或偏移会裁切打印内容，请先校准。");
    }
    public int Submit(IReadOnlyList<Raster> rasters,string? file)
    {
        if(dc==0||rasters.Count<1)throw new InvalidOperationException("没有待打印的记录");
        if(Queue.ToFile!=!string.IsNullOrWhiteSpace(file))throw new InvalidOperationException("文件端口与目标路径不匹配");
        foreach(var r in rasters)Validate(r);
        if(file!=null) file=Path.GetFullPath(file);
        var doc=new DocInfo{size=Marshal.SizeOf<DocInfo>(),name="LabelDesk · "+rasters.Count+" 张",output=file};
        int job=StartDoc(dc,ref doc);Require(job>0,"提交打印任务");
        try
        {
            foreach(var r in rasters)
            {
                Require(StartPage(dc)>0,"开始新标签");
                // Pack only visible pixels after verifying that no black pixel can be clipped.
                int x=Math.Max(0,Left),y=Math.Max(0,Top);
                int w=Math.Min(W-x,r.Width+Left-x),h=Math.Min(H-y,r.Height+Top-y);
                int stride=((w+31)/32)*4;
                byte[] data=new byte[stride*h],info=new byte[48];
                void Put(int offset,int n)=>BitConverter.GetBytes(n).CopyTo(info,offset);
                Put(0,40);Put(4,w);Put(8,h);info[12]=1;info[14]=1;Put(20,data.Length);Put(32,2);
                Put(40,0xffffff);Put(44,0);
                for(int j=0;j<h;j++)
                {
                    int source=(y-Top+j)*r.Width+x-Left;
                    int target=(h-1-j)*stride;
                    for(int i=0;i<w;i++)
                        if(r.Gray[upsideDown?r.Gray.Length-1-source-i:source+i]==0)data[target+i/8]|=(byte)(128>>(i%8));
                }
                int lines=SetDIBitsToDevice(dc,x,y,w,h,0,0,0,h,data,info,0);
                Require(lines==h,"写入 1 位原始点阵");
                Require(EndPage(dc)>0,"完成标签");
            }
            Require(EndDoc(dc)>0,"结束打印作业");
            return job;
        }
        catch{AbortDoc(dc);throw;}
    }
    public static Raster Target(double width,double height)
    {
        int w=Render.Px(width),h=Render.Px(height);
        using SKBitmap b=new(w,h,SKColorType.Gray8,SKAlphaType.Opaque);
        using SKCanvas canvas=new(b);
        canvas.Clear(SKColors.White);
        using var ink=new SKPaint{Style=SKPaintStyle.Stroke,StrokeWidth=3,Color=SKColors.Black};
        using var print=new SKPaint{Color=SKColors.Black};
        int gap=Render.Px(Math.Min(5,Math.Min(width,height)*.2));
        int dx=Render.Px(Math.Min(50,Math.Floor(width-2*Render.Mm(gap))));
        int dy=Render.Px(Math.Min(30,Math.Floor(height-2*Render.Mm(gap))));
        canvas.DrawRect(gap,gap,dx,dy,ink);
        foreach(int x in new[]{gap,gap+dx})
        foreach(int y in new[]{gap,gap+dy})
        {
            canvas.DrawLine(x-24,y,x+24,y,ink);canvas.DrawLine(x,y-24,x,y+24,ink);
        }
        using var font=new SKFont(SKTypeface.Default,Math.Min(48,dx/20f));
        canvas.DrawText($"{Render.Mm(dx):0} x {Render.Mm(dy):0} mm",gap+dx/2,gap+dy/2,SKTextAlign.Center,font,print);
        for(int i=1;Render.Px(i)<dx;i++)canvas.DrawLine(gap+Render.Px(i),gap,gap+Render.Px(i),gap+(i%5==0?24:12),ink);
        canvas.Flush();return new(w,h,Render.Pixels(b),[]);
    }
}
