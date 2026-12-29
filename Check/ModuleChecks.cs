using LabelDesk;
using LabelDesk.Printing;
using LabelDesk.Vision;
using System.IO;

internal static class ModuleChecks
{
    // Change the values as well as the measured pitch. Verify the entire
    // symbol at the module centres, including the final bar on long EIDs.
    public static int Run()
    {
        const string dir=".work/verify/modules";
        Directory.CreateDirectory(dir);
        var rng=new Random(7361);
        string RandomText(int length,string alphabet="0123456789")=>
            new(Enumerable.Range(0,length).Select(_=>alphabet[rng.Next(alphabet.Length)]).ToArray());
        int count=0,failed=0,modules=0;
        using var list=new StreamWriter(Path.Combine(dir,"test.tsv"));
        foreach(double pitch in new[]{3.5,3.61,3.72,3.78,3.83,3.875,3.90,3.947,3.99,4,4.021,4.095,4.25,4.44,4.5,5.65,5.92,6.17,7.08})
        for(int trial=0;trial<10;trial++)
        for(int type=0;type<5;type++)
        {
            bool ean=type==0,compact=type==1;
            var kind=ean?Kind.Ean13:Kind.Code128;
            string value=type switch{
                0=>"2"+RandomText(11),
                1 or 2=>RandomText(32),
                3=>"TEST"+RandomText(12,"ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789"),
                _=>RandomText(15)
            };
            if(ean)value+=Enumerable.Range(0,10).First(d=>Fields.Ean(value+d));
            var m=Codecs.Encode(kind,value,compact);
            if(m.Width*pitch>Render.Px(96))continue;
            var p=new Element{Kind=kind,Dots=(int)Math.Round(pitch),RasterModuleDots=pitch,
                X=5,Y=1,W=96,H=5,Content="{code}",Caption=false,Compact128=compact};
            var layout=new Layout{Width=106,Height=8,DarkBackground=trial%2==1,Elements=[p]};
            if(layout.DarkBackground)p.Panel=new(4,0,4,0);
            Library.Validate(layout);
            var im=Render.Make(layout,new(){{"code",value}});
            var errors=im.Errors;
            int row=Render.Px(3)*im.Width+Render.Px(p.X);
            int end=(int)Math.Round(pitch*m.Width);
            if(im.Gray[row]!=0||im.Gray[row+end-1]!=0||im.Gray[row-1]!=255||im.Gray[row+end]!=255)
                errors.Add("boundary mismatch");
            for(int i=0;i<m.Width;i++)
            {
                if((im.Gray[row+(int)((i+.5)*pitch)]==0)!=m[i,0]){errors.Add("module mismatch");break;}
            }
            if(errors.Count>0){
                failed++;
                if(failed<=10)Console.WriteLine($"FAIL {pitch} {type} {trial} "+string.Join(",",errors));
            }
            string name=$"test{count:0000}.png";
            list.WriteLine($"{name}\t{value}\t{pitch}\t{type}");
            File.WriteAllBytes(Path.Combine(dir,name),im.Png());
            count++;modules+=m.Width;
        }
        Console.WriteLine($"pitch {count-failed}/{count} verified, {modules} module centres");
        return failed>0?1:0;
    }
}
