using System.IO;
using System.Text.Json;
using LabelDesk;
using LabelDesk.Printing;

// Compare actual glyphs at multiple candidate sizes, in the same imager used for
// output. Only static type and synthetic data are put in this developer chart.
internal static class TypeStudy
{
    public static int Run(bool segments=false)
    {
        var t=Library.Read("LabelDesk/assets/Enjoy100.tlabel");
        var data=t.Sample();data["date"]="2026.09";
        string dir=segments?".work/verify/studyParts":".work/verify/study";
        if(segments)
        {
            var parts=new List<Element>();
            foreach(string name in new[]{"型号","CMIIT ID","执行标准","热线","网址","商城","查验网址"})
            {
                int i=t.Elements.FindIndex(p=>p.Name==name);
                var line=t.Elements[i].Resolve(data);
                if(!line.StartsWith(t.Elements[i-1].Content))line=t.Elements[i-1].Content+line;
                int k=line.IndexOf(':')+1;
                foreach(var part in new[]{line[..k],line[k..].Trim()})
                    parts.Add(new(){Content=part,X=1,Y=1,W=43,H=2,TextMm=1.746,Font="HarmonyOS Sans SC"});
            }
            t.Elements=parts;
        }
        Directory.CreateDirectory(dir);
        var positions=new List<object>();
        var sheets=new List<Layout>();
        for(int i=0;i<t.Elements.Count;i++)
        {
            var p=t.Elements[i];
            if(p.Kind!=Kind.Text)continue;
            for(int j=-12;j<=12;j++)
            {
                int a=positions.Count/220, k=positions.Count%220;
                if(k==0)sheets.Add(new(){Width=99,Height=282});
                var obj=p.Copy();
                obj.X=k%2==0?2.54:50.80;
                obj.Y=.254+k/2*2.54;
                obj.TextMm=Math.Round(p.TextMm+j*.004,4);
                obj.Frame=false;
                sheets[a].Elements.Add(obj);
                positions.Add(new{i,j,a,x=Render.Px(obj.X),y=Render.Px(obj.Y),mm=obj.TextMm,text=obj.Resolve(data)});
            }
        }
        for(int a=0;a<sheets.Count;a++){
            var image=Render.Make(sheets[a],data,false);
            File.WriteAllBytes(Path.Combine(dir,"shape"+a+".png"),image.Png());
        }
        File.WriteAllText(Path.Combine(dir,"type.json"),JsonSerializer.Serialize(positions));
        Console.WriteLine($"{positions.Count} measured type samples on {sheets.Count} sheets");
        return 0;
    }
}
