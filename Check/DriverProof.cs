using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using LabelDesk;
using LabelDesk.Printing;

internal static class DriverProof
{
    // Capture the output of the installed TX610 driver to a developer file only.
    // Use one sample and a batch with visibly distinct synthetic serial numbers.
    public static int Run()
    {
        var t=Library.Read(Path.Combine(AppContext.BaseDirectory,"assets","Enjoy100.tlabel"));
        string dir=Path.GetFullPath(".work/verify/driver");
        Directory.CreateDirectory(dir);
        foreach(int count in new[]{1,10})
        {
            using var device=new WindowsPrinter(new PrinterSettings(),t.Width,t.Height);
            if(!device.Queue.Port.Equals("FILE:",StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("仅允许本机 FILE: 端口");
            Console.WriteLine($"{device.Description} / {device.Left}, {device.Top}");
            var pages=new List<Raster>();
            for(int i=0;i<count;i++)
            {
                var row=t.Sample();
                row["sn"]="TEST"+i.ToString("D12");
                row["date"]="2026.09";
                var raster=Render.Make(t,row);
                device.Validate(raster);
                File.WriteAllBytes(Path.Combine(dir,$"source-{i}.png"),raster.Png());
                pages.Add(raster);
            }
            string file=Path.Combine(dir,$"test-{count}.prn");
            device.Submit(pages,file);
            Verify(device,pages,file);
        }
        return 0;
    }

    // Local TSC driver, DIRECTION 0,0, monochrome BITMAP data in mode 1.
    // Decode in device coordinates so an unexpected displacement is not hidden
    // by aligning bounding boxes after the fact.
    static void Verify(WindowsPrinter device,List<Raster> pages,string file)
    {
        var bytes=File.ReadAllBytes(file);
        string view=Encoding.Latin1.GetString(bytes);
        if(!view.Contains("DIRECTION 0,0\r\n"))throw new InvalidDataException("Unexpected direction");
        var command=new Regex(@"BITMAP (\d+),(\d+),(\d+),(\d+),1,|PRINT 1,1\r\n");
        int offset=0,pageIndex=0;
        var decoded=new byte[pages[0].Gray.Length];
        Array.Fill(decoded,(byte)255);
        while(command.Match(view,offset) is { Success:true } match)
        {
            var page=pages[pageIndex];
            offset=match.Index+match.Length;
            if(match.Value.StartsWith("PRINT"))
            {
                if(!decoded.AsSpan().SequenceEqual(page.Gray))
                    throw new InvalidDataException($"Page {pageIndex+1} pixels differ");
                pageIndex++;
                Array.Fill(decoded,(byte)255);
                continue;
            }
            int Field(int i)=>int.Parse(match.Groups[i].Value);
            int bx=Field(1),by=Field(2),stride=Field(3),height=Field(4);
            for(int j=0;j<height;j++)
            for(int i=0;i<stride*8;i++)
            {
                if((bytes[offset+j*stride+i/8]&(128>>(i%8)))!=0)continue;
                int x=device.W-1-device.Left-bx-i,y=device.H-1-device.Top-by-j;
                if((uint)x>=page.Width||(uint)y>=page.Height)throw new InvalidDataException("Ink outside label");
                decoded[y*page.Width+x]=0;
            }
            offset+=stride*height;
        }
        if(pageIndex!=pages.Count)throw new InvalidDataException("Missing page");
        Console.WriteLine($"PASS FILE: {pageIndex} pages, {view.Split('\r')[0]}, {decoded.Length*pageIndex:N0} dots, zero differences");
    }
}
