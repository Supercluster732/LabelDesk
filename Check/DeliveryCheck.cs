using System.IO;
using LabelDesk;
using LabelDesk.Printing;
using LabelDesk.Vision;
using OpenCvSharp;

// Compare the output of a freshly extracted distribution with the locally
// delivered files. The user's identifiers are never put in a log.
internal static class DeliveryCheck
{
    public static int Run(string photo,bool pngOnly=false)
    {
        static void Require(bool ok,string name)
        {
            if(!ok)throw new InvalidDataException(name);
            Console.WriteLine("PASS "+name);
        }
        string folder=Path.GetFullPath(".work/verify/check-release-"+Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        var package=Library.Read(Path.Combine(AppContext.BaseDirectory,"assets","Enjoy100.tlabel"));
        string local=Path.GetFullPath("../单机输出/畅享100ProMax-v4");
        string samples=Path.GetFullPath("release/畅享100ProMax-v4");
        Console.WriteLine("QA "+folder);
        Console.WriteLine("Library "+typeof(Btw).Assembly.Location);
        using var reader=new Analyzer();
        var row=reader.Read(photo,[package]);
        var keys=package.Keys();
        Require(package.Revision is 4 or 5&&row.Ready&&row.Codes.Count==4&&keys.Length==13,"13 fields, four decoded codes");
        Require(row.Values["date"]=="2026.09"&&row.Values["demo"]=="演示样机"&&
                row.Values["name"]=="华为畅享 100 Pro Max","date, demo, product spaces");
        void Same(byte[] actual,string expected,string title)
        {
            using var a=Cv2.ImDecode(actual,ImreadModes.Grayscale);
            using var b=Cv2.ImDecode(File.ReadAllBytes(expected),ImreadModes.Grayscale);
            using var delta=new Mat();
            Cv2.Absdiff(a,b,delta);
            int mismatch=Cv2.CountNonZero(delta);
            Require(a.Width==1772&&a.Height==1181&&mismatch==0,title+" pixels different = "+mismatch);
        }
        var label=Render.Make(package,row.Values);
        bool calibrated=package.Revision==5;
        string calibratedDir=Path.GetFullPath("../单机输出/PNG对齐");
        Same(label.Png(),calibrated?Path.Combine(calibratedDir,"畅享100ProMax-右端锁定-600dpi.png"):Path.Combine(local,"独立打印-600dpi.png"),"unit raster");
        var scan=reader.Read(photo,[],width:75,height:50);
        var draft=Designer.Draft(scan,[package],false);
        var changed=keys.Where(k=>scan.Values.GetValueOrDefault(k)!=row.Values.GetValueOrDefault(k)).ToList();
        Require(changed.Count==0,"same 13 field values from unassisted photo draft, different keys "+string.Join(",",changed));
        Library.CheckSource(draft,scan);
        Require(draft.Elements.Where(p=>p.NeedsReview).All(p=>p.Kind==Kind.Triangle||
            calibrated&&p.Kind==Kind.Text&&p.Content is "华为商城:" or "www.vmall.com" or "Only for sale and warranty in the Chinese mainland"),
            "review flags confined to inspected triangle or corrected boilerplate");
        var testCopy=draft.Copy();
        foreach(var p in testCopy.Elements)p.NeedsReview=false;
        testCopy.Approved=true;testCopy.FontVersions=Render.FontVersions(testCopy);
        var library=new Library(Path.Combine(folder,"profile"));
        var saved=library.Save(testCopy,false);
        var reload=Library.Read(library.Revisions(saved).First());
        var rebound=reader.Read(photo,[reload]);
        Require(rebound.Ready&&keys.All(k=>row.Values[k]==rebound.Values.GetValueOrDefault(k)),"new template saved, reloaded and matched, identical fields");
        string auto=Path.Combine(local,"自动制模对照");
        Same(Render.Make(reload,rebound.Values).Png(),calibrated?Path.GetFullPath("../单机输出/V2.0/畅享100ProMax-自动制模-600dpi.png"):Path.Combine(auto,"原照自动制模-独立点阵.png"),"reloaded draft");
        // V2 ships independent PNG output only. Keep the native comparison
        // below for the original v4 package and its saved documents.
        if(pngOnly||calibrated)return 0;
        void Export(string name,Layout layout,Scan values,bool generic,string expected)
        {
            var dir=Path.Combine(folder,name);
            Directory.CreateDirectory(dir);
            string msg=Btw.Export(new(layout,values.Values,"TSC TX610",2.6,Path.Combine(dir,name+".btw"),generic),dir);
            Console.WriteLine(msg);
            Same(File.ReadAllBytes(Path.Combine(dir,"proof.png")),expected,name);
        }
        Export("unit",package,row,false,Path.Combine(local,"畅享100ProMax-原照单机.png"));
        Export("generic",package,row,true,Path.Combine(samples,"通用模板-2016R2-TEST.png"));
        Export("draft",reload,rebound,false,Path.Combine(auto,"原照自动制模-BTW重开.png"));
        return 0;
    }
}
