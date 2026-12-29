namespace LabelDesk.Vision;

// Language priors apply to visible words, not to the product, serial numbers,
// dates or regulatory identifiers. Never add lines at guessed coordinates.
internal static class PhotoText
{
    static readonly string[] Boilerplate=
    [
        "Only for sale and warranty in the Chinese mainland",
        "进网许可标志查验网址:https://jwxk.miit.gov.cn",
        "网址:https://consumer.huawei.com/cn",
        "华为商城:www.vmall.com",
        "仅限中国大陆境内销售与维保","本产品已获进网许可"
    ];
    static string Letters(string text)=>Regex.Replace(Fields.Normal(text),@"[^\p{L}\d]","");
    static int Distance(string a,string b)
    {
        int[] row=Enumerable.Range(0,b.Length+1).ToArray();
        for(int i=0;i<a.Length;i++)
        {
            int prev=row[0]++;
            for(int j=0;j<b.Length;j++)
            {
                int next=row[j+1];
                row[j+1]=Math.Min(Math.Min(next,row[j])+1,prev+(a[i]==b[j]?0:1));
                prev=next;
            }
        }
        return row[^1];
    }
    static string? Phrase(string text)
    {
        string raw=Letters(text);
        if(raw.Length<7||raw.Any(char.IsDigit))return null;
        foreach(string phrase in Boilerplate)
        {
            string canon=Letters(phrase);
            int max=canon.Length/7;
            if(Math.Abs(canon.Length-raw.Length)>max)continue;
            if(phrase.Contains("://")&&!text.Contains('/')&&!text.Contains('.'))continue;
            if(Distance(raw,canon)<=max)return phrase;
        }
        return null;
    }

    public static bool Fixed(string text)=>Boilerplate.Contains(text);
    public static string Format(string line)
    {
        string text=line.Normalize(NormalizationForm.FormKC).Trim();
        // OCR can collapse the two neighbouring i strokes in a licence
        // lookup address. Keep the photographed host, path and protocol.
        if(text.StartsWith("进网许可")&&text.Contains("网址"))
            text=Regex.Replace(text,@"\.mit\.gov\.cn(?=/|$)",".miit.gov.cn",RegexOptions.IgnoreCase);
        var phrase=Phrase(text);
        if(phrase!=null)return phrase;
        string compact=Regex.Replace(text,@"\s+","");
        if(Regex.IsMatch(compact,@"^机身内存:?\d+(GB|TB)RAM\+\d+(GB|TB)ROM$",RegexOptions.IgnoreCase))
            return Regex.Replace(compact,@"(GB|TB)(R[AO]M)","$1 $2",RegexOptions.IgnoreCase);
        if(Regex.IsMatch(compact,@"^执行标准:?Q/[A-Za-z]+\d{3,6}-\d{4}$"))
            return Regex.Replace(compact,@"(?<=[A-Za-z])(?=\d{3,6}-\d{4}$)"," ");
        if(Analyzer.Key(text)=="name")
        {
            text=Regex.Replace(text,@"^(HUAWEI|HONOR)(?=[A-Za-z])","$1 ",RegexOptions.IgnoreCase);
            text=Regex.Replace(text,@"(?<=[\u3400-\u9fff]|[A-Za-z]{2})(?=\d{2,4}(?:$|\s|Pro|Max|Air|Plus|Ultra))"," ");
            text=Regex.Replace(text,@"(?<=\d|Pro|Max)(?=Pro|Max|Air|Plus|Ultra)"," ");
        }
        return text;
    }
    public static void Refine(Scan scan)
    {
        for(int i=0;i<scan.Lines.Count;i++)
        {
            var l=scan.Lines[i];
            string text=Format(l.Text);
            if(Regex.IsMatch(text,@"^20\d{2}(?:0[1-9]|1[0-2])$")&&
                scan.Lines.Any(a=>a.Text is "合" or "格" or "合格"&&Math.Abs(a.Region.CX-l.Region.CX)<2&&
                    l.Region.Y-a.Region.CY is >0 and <9))
                text=text.Insert(4,".");
            if(l.Text==text)continue;
            bool inferred=Regex.Replace(Fields.Normal(l.Text),@"\s","")!=Fields.Normal(text);
            scan.Lines[i]=l with{Text=text,Source=l.Text,Review=inferred};
        }
    }
}
