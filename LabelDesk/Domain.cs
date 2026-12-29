namespace LabelDesk;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Kind { Text, Code128, Ean13, Image, Box, Triangle, Qr }
// Small measured origin and font-size corrections, in mm, for the 2016 GDI renderer.
public sealed record NativeTextFit(double X,double Y,double Size);
public sealed record LightPanel(double Left,double Top,double Right,double Bottom);
public sealed class Element
{
    public string Name { get; set; } = "文本";
    public Kind Kind { get; set; }
    public string Content { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public double W { get; set; } = 20;
    public double H { get; set; } = 2;
    public double TextMm { get; set; } = 1.72;
    public string Font { get; set; } = "Microsoft YaHei";
    public bool Bold { get; set; }
    public bool Center { get; set; }
    public bool Locked { get; set; }
    public bool NeedsReview { get; set; }
    public bool Frame { get; set; }
    public double Stroke { get; set; } = .16;
    public int Dots { get; set; } = 4;
    // A measured linear pitch is optional. Legacy templates and QR symbols
    // use the integer module count as before.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public double? RasterModuleDots { get; set; }
    [JsonIgnore] public double Pitch => Kind==Kind.Qr?Dots:RasterModuleDots??Dots;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public LightPanel? Panel { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public bool Compact128 { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public bool MatrixEan { get; set; }
    public bool Caption { get; set; } = true;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public double CaptionX { get; set; }
    // Signed distance from the first printed bar to the first ink column of the caption.
    // Null preserves the original raster layout, including for older templates.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public double? RasterCaptionInsetMm { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public double CaptionY { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public NativeTextFit? NativeFit { get; set; }
    public string Prefix { get; set; } = "";
    public string? Mask { get; set; }
    public string? Vector { get; set; }
    public string? Fingerprint { get; set; }
    [JsonIgnore] public bool Barcode => Kind is Kind.Ean13 or Kind.Code128 or Kind.Qr;
    [JsonIgnore] public string TypeLabel => Kind switch
    {
        Kind.Text=>"文本", Kind.Code128=>"Code 128", Kind.Ean13=>"EAN-13", Kind.Image=>"透明图标",
        Kind.Box=>"矩形", Kind.Triangle=>"三角形", _=>"二维码"
    };
    [JsonIgnore] public double TotalH => H + (Caption && Kind is Kind.Code128 or Kind.Ean13 ? TextMm + .22 + CaptionY : 0);
    [JsonIgnore] public string Description => (NeedsReview ? "●  " : "") + (Locked ? "锁定  " : "") + Name;
    public override string ToString() => Description;
    public IEnumerable<string> Keys() => Fields.Tokens.Matches(Content).Select(m=>m.Groups[1].Value);
    public string Resolve(Values v) => Fields.Tokens.Replace(Content,m=>v.GetValueOrDefault(m.Groups[1].Value,""));
    public Element Copy() => (Element) MemberwiseClone();
}

public sealed class Layout
{
    public int Schema { get; set; } = 1;
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public int Revision { get; set; } = 1;
    public string Title { get; set; } = "新标签";
    public double Width { get; set; } = 75;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public bool DarkBackground { get; set; }
    public double Height { get; set; } = 50;
    public int SnLength { get; set; }
    public bool Approved { get; set; }
    public Values Match { get; set; } = new();
    public Values FontVersions { get; set; } = new();
    public List<Element> Elements { get; set; } = [];
    [JsonIgnore] public string Size => $"{Width:0.##} × {Height:0.##} mm";
    [JsonIgnore] public string Display => $"{Title}  ·  v{Revision}" + (Approved ? "" : "  (草稿)");
    public override string ToString() => Display;
    public Layout Copy() => JsonSerializer.Deserialize<Layout>(JsonSerializer.Serialize(this))!;
    public string[] Keys() => Elements.SelectMany(p=>p.Keys()).Distinct().OrderBy(Fields.Order).ToArray();
    public Values Sample()
    {
        var v = Fields.Sample();
        foreach(var (k,s) in Match) if (Fields.SpecKeys.Contains(k)) v[k]=s;
        if(SnLength>0) v["sn"]="TEST".PadRight(SnLength,'0')[..SnLength];
        foreach(var p in Elements.Where(p=>p.Barcode))
            foreach(var k in p.Keys()) v.TryAdd(k,p.Kind==Kind.Ean13?"2000000000008":"TEST001");
        foreach(var k in Keys()) v.TryAdd(k,"示例");
        return v;
    }
}

public static class Fields
{
    public static readonly Regex Tokens=new(@"\{([A-Za-z][A-Za-z0-9_]*)\}",RegexOptions.Compiled);
    public static readonly Values Titles = new()
    {
        ["imei1"]="IMEI 1",["sn"]="S/N",["imei2"]="IMEI 2",["ean"]="商品条码",["name"]="品名",["model"]="型号",
        ["capacity"]="容量",["color"]="颜色",["date"]="合格日期",["demo"]="演示标识",["network"]="网络版本",
        ["cmiit"]="CMIIT ID",["standard"]="执行标准",["meid"]="MEID",["eid"]="EID",["processor"]="处理器"
    };
    public static readonly string[] SpecKeys = ["ean","name","model","capacity","color","network","cmiit","standard","processor"];
    public static string Label(string key)=>Titles.GetValueOrDefault(key,key);
    public static int Order(string key)=>Titles.Keys.ToList().IndexOf(key) is int i && i>=0 ? i:99;
    public static string Normal(string value)=>Regex.Replace(value.Normalize(NormalizationForm.FormKC).ToUpperInvariant(),@"[\s·:：,，]","");
    public static Values Sample()=>new()
    {
        ["imei1"]="000000000000018", ["imei2"]="000000000000026", ["sn"]="TEST000000000001", ["ean"]="2000000000008",
        ["name"]="示例手机",["model"]="TEST-01",["capacity"]="256GB",["color"]="示例白",["demo"]="演示样机",
        ["date"]="2000.01",["network"]="全网通版",["cmiit"]="TEST0000",["standard"]="TEST",["meid"]="00000000000000",
        ["eid"]=new string('0',32),["processor"]="TEST"
    };
    public static bool Imei(string s)=>Regex.IsMatch(s,@"^[0-9]{15}$") && s.Select((c,i)=>(c-'0')*(1+i%2)).Sum(i=>i/10+i%10)%10==0;
    public static bool Ean(string s)=>Regex.IsMatch(s,@"^[0-9]{13}$") && s.Select((c,i)=>(c-'0')*(1+i%2*2)).Sum()%10==0;
    static bool ValidDate(string value)
    {
        var m=Regex.Match(value,@"^(?<year>(19|20)[0-9]{2})(?<sep>[./-])(?<month>0[1-9]|1[0-2])(?:\k<sep>(?<day>[0-3][0-9]))?$");
        if(!m.Success)return false;
        if(!m.Groups["day"].Success)return true;
        int Read(string name)=>int.Parse(m.Groups[name].Value,CultureInfo.InvariantCulture);
        int day=Read("day");
        return day>=1&&day<=DateTime.DaysInMonth(Read("year"),Read("month"));
    }
    public static List<string> Validate(Layout t, Values v)
    {
        List<string> errors=[];
        var keys=t.Keys();
        foreach(var k in keys)
        {
            string s=v.GetValueOrDefault(k,"");
            if (k=="demo" && v.ContainsKey(k) && s=="") continue;
            if (string.IsNullOrWhiteSpace(s)) errors.Add(Label(k)+" 缺失");
            else if (s.Length>512 || s.Any(char.IsControl)) errors.Add(Label(k)+" 内容过长或含控制符");
            else if (k is "imei1" or "imei2" && !Imei(s)) errors.Add(Label(k)+" 应为 15 位且通过 Luhn 校验");
            else if (k=="sn" && t.SnLength>0 && s.Length!=t.SnLength) errors.Add($"S/N 应为 {t.SnLength} 位");
            else if (k=="ean" && !Ean(s)) errors.Add("EAN-13 长度或校验位错误");
            else if (k=="eid" && !Regex.IsMatch(s,"^[0-9]{32}$")) errors.Add("EID 应为 32 位数字");
            else if (k=="date" && !ValidDate(s)) errors.Add("请核对日期，如 2026.09");
        }
        if(keys.Contains("imei1") && keys.Contains("imei2") && v.TryGetValue("imei1",out var a) && a!="" && a==v.GetValueOrDefault("imei2")) errors.Add("两个 IMEI 不能相同");
        foreach(var e in t.Elements.Where(x=>x.Barcode))
        {
            var s=e.Resolve(v);
            if(e.Kind==Kind.Ean13 && !Ean(s)) errors.Add(e.Name+" 不是有效商品码");
            if(e.Kind==Kind.Code128 && !Regex.IsMatch(s,@"^[ -~]{1,80}$")) errors.Add(e.Name+" 仅支持可打印 ASCII 字符");
        }
        return errors.Distinct().ToList();
    }
}

public record Mark(double X, double Y, double W, double H)
{
    [JsonIgnore] public double CX => X+W/2;
    [JsonIgnore] public double CY => Y+H/2;
    public Mark Expand(double x,double y)=>new(X-x,Y-y,W+x*2,H+y*2);
    public static Mark Of(Element e)=>new(e.X,e.Y,e.W,e.TotalH);
}
public sealed record ReadCode(string Type,string Text,Mark Region,bool Compact=false,bool PatternOnly=false,bool Enhanced=false);
public sealed record TextLine(string Text,double Score,Mark Region,string? Source=null,bool Review=false);
public sealed class Scan
{
    public string File {get;set;}="";
    public byte[] AnalysisImage {get;set;}=[];
    public bool DarkBackground {get;set;}
    public List<Mark> Panels {get;set;}=[];
    public byte[] Aligned {get;set;}=[];
    public byte[] Thumbnail {get;set;}=[];
    public double Width {get;set;}
    public double Height {get;set;}
    public double[] Corners {get;set;}=[];
    public int Turns {get;set;}
    public bool BorderFound {get;set;}
    public bool ManualCorners {get;set;}
    public List<TextLine> Lines {get;set;}=[];
    public string FontEstimate {get;set;}="";
    public List<ReadCode> Codes {get;set;}=[];
    public Values Values {get;set;}=new();
    public Dictionary<string,Mark> Regions {get;set;}=new();
    public Values Alerts {get;set;}=new();
    public List<string> Notes {get;set;}=[];
    public string? MatchedId {get;set;}
    public int MatchedRevision {get;set;}
    public bool Uncertain {get;set;}
    public bool Verified {get;set;}
    public bool Printed {get;set;}
    public List<string> Errors {get;set;}=[];
    public string? Duplicate {get;set;}
    public string State => Printed?"已提交":Errors.Count>0||Duplicate!=null?"待处理":Verified?"已核对": "可导出";
    public string DisplayName => Path.GetFileName(File);
    public string Model => Values.GetValueOrDefault("model","—");
    public string Serial => Values.GetValueOrDefault("sn","—");
    public string IdText => Values.GetValueOrDefault("imei1","—");
    public bool Ready => Errors.Count==0 && Duplicate==null && !Printed && MatchedId!=null;
    public IEnumerable<string> Issues => Errors.Concat(Duplicate==null?[]:[Duplicate]);
    // Cache only the validation result, never full page images for every batch row.
    // Library revisions are immutable. A switched template or any edit invalidates it.
    Layout? testedLayout;
    int testedRevision;
    Values testedFields=[];
    string[] rasterErrors=[];
    void CheckRaster(Layout layout)
    {
        if(layout!=testedLayout||testedRevision!=layout.Revision||testedFields.Count!=Values.Count||
            Values.Any(pair=>testedFields.GetValueOrDefault(pair.Key)!=pair.Value))
        {
            try{rasterErrors=Printing.Render.Make(layout,Values).Errors.ToArray();}
            catch(Exception e){rasterErrors=[e.Message];}
            testedLayout=layout;testedRevision=layout.Revision;testedFields=new(Values);
        }
        Errors.AddRange(rasterErrors);
    }
    public void Check(Layout? t)
    {
        Errors=[];
        if(t==null || Uncertain) Errors.Add("请指定匹配的模板");
        if(t!=null)
        {
            if(MatchedId!=t.Id || MatchedRevision!=t.Revision)
            {
                Verified=false;
                Errors.Add("模板版本已变更，请重新识别照片");
            }
            if(!t.Approved || t.Elements.Any(p=>p.NeedsReview)) Errors.Add("模板还是草稿，请到「模板库」点「编辑」，核对并保存后重新识别");
            Errors.AddRange(Fields.Validate(t,Values));
            if(!Verified)
            {
                foreach(var k in t.Keys()) if(Alerts.TryGetValue(k,out var a)) Errors.Add(a);
                Errors.AddRange(Notes);
                foreach(var k in t.Match.Keys.Intersect(t.Keys()))
                    if(Values.TryGetValue(k,out var val) && Fields.Normal(t.Match[k])!=Fields.Normal(val)) Errors.Add(Fields.Label(k)+" 与模板示例不同");
            }
            if(Errors.Count==0)CheckRaster(t);
        }
        Errors=Errors.Distinct().ToList();
    }
    public static void CheckDuplicates(IEnumerable<Scan> rows,Func<Scan,Layout?> template)
    {
        var seen=new Dictionary<string,Scan>(StringComparer.OrdinalIgnoreCase);
        foreach(var r in rows)
        {
            r.Duplicate=null;
            var keys=template(r)?.Keys()??[];
            foreach(string k in keys.Where(k=>k is "imei1" or "imei2" or "sn" or "meid" or "eid"))
            {
                string value=r.Values.GetValueOrDefault(k,"").Trim();
                if(value.Length==0)continue;
                var key=(k.StartsWith("imei")?"imei":k)+":"+value;
                if(seen.TryGetValue(key,out var previous)&&previous!=r)
                {
                    r.Duplicate=$"{Fields.Label(k)} 与 {previous.DisplayName} 重复";
                    previous.Duplicate="队列内单机号码重复，请删除重复记录";
                }
                else seen[key]=r;
            }
        }
    }
}
