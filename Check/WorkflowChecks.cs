using System.IO;
using LabelDesk;
using LabelDesk.Printing;
using LabelDesk.Vision;

internal static class WorkflowChecks
{
    public static int Run()
    {
        int errors=0;
        void Test(string label,bool success)
        {
            Console.WriteLine((success?"PASS ":"FAIL ")+label);
            if(!success)errors++;
        }
        static bool Rejects(Action act)
        {
            try{act();return false;}catch(InvalidDataException){return true;}
        }
        var t=Library.Read(Path.Combine(AppContext.BaseDirectory,"assets","Enjoy100.tlabel"));
        Render.CheckFonts(t);
        foreach(var bold in new[]{false,true})
        {
            var face=Render.Face(Render.HarmonyFamily,bold);
            using var font=new SkiaSharp.SKFont(face,36);
            Test("HarmonyOS SC "+(bold?"Bold":"Regular"),face.FamilyName==Render.HarmonyFamily
                && face.FontWeight==(bold?700:400) && font.ContainsGlyphs("鸿蒙黑体 ABC123"));
        }
        var valid=t.Sample();
        foreach(var date in new[]{"2000.02.29","2026.09","2026/12/31","2026-09"})
            Test("valid date "+date,Fields.Validate(t,new(valid){["date"]=date}).Count==0);
        foreach(var date in new[]{"2026.02.29","2026.02.31","2026.04.31","2026.00","2026-01/29","20２６.12"})
            Test("reject date "+date,Fields.Validate(t,new(valid){["date"]=date}).Count>0);
        foreach(var (key,value) in new[]{("imei1","000000000000019"),("imei2",valid["imei1"]),("sn",""),("sn","ABCD"),("ean","2000000000010")})
            Test("invalid "+key,Fields.Validate(t,new(valid){[key]=value}).Count>0);
        Test("no demo is explicit",Fields.Validate(t,new(valid){["demo"]=""}).Count==0);
        var noDemo=new Dictionary<string,string>(valid);noDemo.Remove("demo");
        Test("missing demo is not absent",Fields.Validate(t,noDemo).Count>0);
        var a=new Scan{File="a.png",Values=new(valid),MatchedId=t.Id,MatchedRevision=t.Revision,Verified=true};
        a.Check(t);
        Test("valid raster",a.Ready);
        var b=new Scan{File="b.png",Values=new(valid){["imei1"]="000000000000034",["imei2"]="000000000000042",["sn"]="TEST000000000002",
            ["name"]=new string('宽',65)},MatchedId=t.Id,MatchedRevision=t.Revision,Verified=true};
        b.Check(t);Scan.CheckDuplicates([a,b],_=>t);
        Test("non-active row overflow does not block peer",a.Ready&&!b.Ready&&b.Errors.Any(s=>s.Contains("品名")));
        b.Check(t);Test("overflow survives refresh",!b.Ready);
        b.Values["name"]=valid["name"];b.Check(t);Scan.CheckDuplicates([a,b],_=>t);
        Test("corrected row with same EAN",a.Ready&&b.Ready);
        b.Values["imei2"]=valid["imei1"];b.Check(t);Scan.CheckDuplicates([a,b],_=>t);
        Test("cross-slot duplicate",!a.Ready&&!b.Ready&&a.Duplicate!=null&&b.Duplicate!=null);
        Scan.CheckDuplicates([a],_=>t);Test("row recovers after removing duplicate",a.Ready);
        b.Values["imei2"]="000000000000042";b.Values["sn"]=valid["sn"].ToLowerInvariant();
        b.Check(t);Scan.CheckDuplicates([a,b],_=>t);
        Test("case-insensitive serial duplicate",a.Duplicate!=null&&b.Duplicate!=null);
        var bad=t.Copy();bad.Elements[0].X=.4;
        Test("quiet zone",Render.Make(bad,valid).Errors.Any(e=>e.Contains("静区")));
        bad=t.Copy();bad.Elements[0].Font="MissingFont_LabelDesk_2695";
        Test("unknown font never silently substituted",Rejects(()=>Render.FontVersions(bad)));
        bad=t.Copy();bad.FontVersions[bad.Elements[0].Font]="different";
        Test("font revision",Rejects(()=>Render.CheckFonts(bad)));
        var danger=t.Copy();
        danger.Elements[0].Content=valid["imei1"];
        Test("hardcoded IMEI rejected",Rejects(()=>Library.Validate(danger)));
        var badKey=t.Copy();badKey.Elements[0].Content="{imei-?}";
        Test("invalid binding rejected",Rejects(()=>Library.Validate(badKey)));
        string path=Path.GetFullPath(".work/verify/transfer/"+Guid.NewGuid().ToString("N"));
        var first=new Library(Path.Combine(path,"design"));
        var item=first.Save(t,true);
        var changed=item.Copy();changed.Elements.Single(p=>p.Name=="制造商").Y+=.1;
        var next=first.Save(changed,false);
        Test("independent versions",item.Revision==1&&next.Revision==2&&first.Revisions(next).Count==2&&
            Library.Read(first.Revisions(next)[1]).Elements.Single(p=>p.Name=="制造商").Y!=next.Elements.Single(p=>p.Name=="制造商").Y);
        var pkg=Path.Combine(path,"v2.tlabel");
        Library.Export(next,pkg);
        var second=new Library(Path.Combine(path,"print"));
        second.Save(Library.Read(pkg),false);
        var reloaded=new Library(second.Folder);
        var match=reloaded.Find(next.Id)!;
        var from=Render.Make(next,next.Sample());var to=Render.Make(match,match.Sample());
        Test("isolated profile import and 600 dpi pixel equality",match.Revision==next.Revision&&
            from.Errors.Count+to.Errors.Count==0&&from.Gray.SequenceEqual(to.Gray)&&!File.Exists(second.SettingsPath));
        Test("bare IMEI does not imply slot 1",Analyzer.Key("IMEI:"+valid["imei1"]) is not ("imei1" or "imei2"));
        Test("explicit slot 1",Analyzer.Key("IMEI1:"+valid["imei1"])=="imei1");
        Test("explicit slot 2",Analyzer.Key("IMEI2:"+valid["imei2"])=="imei2");
        Test("bare IMEI leading 2 is ambiguous",Analyzer.Key("IMEI:200000000000001") is not ("imei1" or "imei2"));
        Test("generic number with no label not assigned",Analyzer.Key(valid["imei2"])==null);
        Test("license lookup domain keeps its subdomain",PhotoText.Format("进网许可标志查验网址:abc.mit.gov.cn")=="进网许可标志查验网址:abc.miit.gov.cn");
        Test("unrelated addresses not rewritten",PhotoText.Format("支持:abc.mit.gov.cn")=="支持:abc.mit.gov.cn");
        foreach(var icon in t.Elements.Where(e=>e.Kind==Kind.Image))
        {
            using var bmp=SkiaSharp.SKBitmap.Decode(Convert.FromBase64String(icon.Mask!));
            var pixels=bmp.Pixels;
            Test(icon.Name+" transparent corners and open interior",bmp.GetPixel(0,0).Alpha==0&&bmp.GetPixel(bmp.Width-1,bmp.Height-1).Alpha==0&&
                pixels.Count(p=>p.Alpha==0)>pixels.Length/4&&pixels.Any(p=>p.Alpha==255)&&pixels.All(p=>p.Alpha==0||p.Red+p.Green+p.Blue==0));
        }
        return errors;
    }
}
