using SkiaSharp;
namespace LabelDesk;

public sealed class Library
{
    public string Folder {get;}
    public string TemplatePath => Path.Combine(Folder,"templates");
    public string SettingsPath => Path.Combine(Folder,"printer.json");
    public List<string> Warnings {get;}=[];
    public ObservableCollection<Layout> Templates {get;}=[];
    public List<Layout> Removed {get;}=[];
    string RemovedPath=>Path.Combine(Folder,"removed.json");
    public static readonly JsonSerializerOptions Json=new(){ WriteIndented=true, Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, MaxDepth=24 };
    public Library(string? dir=null)
    {
        Folder=dir??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LabelDesk");
        Directory.CreateDirectory(TemplatePath);
        string reference=Path.Combine(AppContext.BaseDirectory,"assets","Enjoy100.tlabel");
        var history=Directory.EnumerateFiles(TemplatePath,"*.tlabel").OrderDescending().ToList();
        if(File.Exists(reference))history.Add(reference);
        foreach(var path in history)
        {
            try{
                Layout layout=Read(path);
                if(Templates.Any(t=>t.Id==layout.Id && t.Revision>=layout.Revision))continue;
                var old=Find(layout.Id);
                if(old!=null) Templates.Remove(old);
                Templates.Add(layout);
            }catch(Exception ex){Warnings.Add(Path.GetFileName(path)+" · "+ex.Message);}
        }
        if(File.Exists(RemovedPath))
        {
            try
            {
                var ids=JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(RemovedPath),Json)??[];
                Removed.AddRange(Templates.Where(t=>ids.Contains(t.Id)));
                foreach(var item in Removed)Templates.Remove(item);
            }
            catch(Exception ex){Warnings.Add("无法读取已移除列表，暂时显示所有模板。"+ex.Message);}
        }
    }
    // Existing queue rows still resolve their original template. Matching new
    // photos always uses Templates alone. No revision files are moved.
    public Layout? Find(string? id)=>Templates.Concat(Removed).FirstOrDefault(t=>t.Id==id);
    public void SetRemoved(IEnumerable<string> ids,bool remove)
    {
        ICollection<Layout> from=remove?Templates:Removed,to=remove?Removed:Templates;
        var selected=ids.ToHashSet();
        var affected=from.Where(t=>selected.Contains(t.Id)).ToList();
        if(affected.Count==0)return;
        var hidden=Removed.Select(t=>t.Id).ToHashSet();
        if(remove)hidden.UnionWith(affected.Select(t=>t.Id));
        else hidden.ExceptWith(affected.Select(t=>t.Id));
        WriteJson(RemovedPath,hidden.Order().ToArray());
        foreach(var item in affected){from.Remove(item);to.Add(item);}
    }
    public IReadOnlyList<string> Revisions(Layout t)=>Directory.GetFiles(TemplatePath,t.Id+"-*.tlabel").OrderDescending().ToList();
    public static Layout Read(string path)
    {
        if(new FileInfo(path).Length>20_000_000)throw new InvalidDataException("模板包超过 20 MB");
        Layout t=JsonSerializer.Deserialize<Layout>(File.ReadAllText(path),Json)??throw new InvalidDataException("未找到模板布局");
        Validate(t);
        return t;
    }
    public static void Validate(Layout t)
    {
        if(t.Schema!=1||!Guid.TryParseExact(t.Id,"N",out _)||t.Revision is <1 or >999999||string.IsNullOrWhiteSpace(t.Title)||t.Title.Length>120)
            throw new InvalidDataException("不支持的模板版本或名称");
        if(t.Width is <10 or >106 || t.Height is <8 or >300 || t.SnLength is <0 or >80)
            throw new InvalidDataException("TX610 标签范围为宽 10–106、高 8–300 mm，S/N 长度为 0–80");
        if(t.Elements==null || t.Elements.Count is <1 or >300 || t.Match==null || t.FontVersions==null)
            throw new InvalidDataException("模板对象数应为 1–300");
        if(t.Match.Any(x=>!Fields.SpecKeys.Contains(x.Key)||x.Value==null||x.Value.Length>240))
            throw new InvalidDataException("匹配表中只允许存放商品规格");
        long area=0;
        foreach(var p in t.Elements)
        {
            if(p==null || p.Content==null || p.Name==null || p.Font==null||p.Prefix==null || p.Name.Length>160||p.Font.Length>120||p.Content.Length>1500 ||p.Prefix.Length>100||
               !Enum.IsDefined(p.Kind)||p.X is < -10 or >120||p.Y is < -10 or >315||p.W is <=0 or >120||p.H is <=0 or >310||
               p.TextMm is <.4 or >50||p.Dots is <1 or >64||p.Stroke is <=0 or >5)throw new InvalidDataException("模板中的对象数据超出范围");
            if(p.RasterModuleDots is double pitch&&(p.Kind is not (Kind.Code128 or Kind.Ean13)||
               pitch is <3.5 or >64||Math.Abs(pitch-p.Dots)>.5))
                throw new InvalidDataException(p.Name+" 条码模块宽度无效");
            string literal=Fields.Tokens.Replace(p.Content,"");
            if(p.Panel is {} panel&&new[]{panel.Left,panel.Top,panel.Right,panel.Bottom}.Any(a=>a is <0 or >300)||
               p.RasterCaptionInsetMm is < -25 or >25||Math.Abs(p.CaptionX)>25||p.CaptionY is < -.1 or >25||
               p.NativeFit is {} fit&&(Math.Abs(fit.X)>1||Math.Abs(fit.Y)>1||Math.Abs(fit.Size)>.2))
                throw new InvalidDataException(p.Name+" 文字微调超出范围");
            if(literal.IndexOfAny(['{','}'])>=0)
                throw new InvalidDataException(p.Name+" 包含无效绑定，字段名应以英文字母开头，只包含字母、数字及下划线。");
            if(Regex.IsMatch(literal,@"(?<![0-9])(?:[0-9]{15}|[0-9]{32})(?![0-9])")||
               p.Kind==Kind.Code128&&!p.Keys().Any()&&Regex.IsMatch(Fields.Normal(p.Prefix),@"^(?:IMEI[12]?|S/?N|MEID|EID)$"))
                throw new InvalidDataException(p.Name+" 含固定单机号码，请改为绑定字段。");
            if(p.Kind==Kind.Image)
            {
                if(string.IsNullOrEmpty(p.Mask))throw new InvalidDataException(p.Name+" 未提供图标");
                using var data=SKData.CreateCopy(Convert.FromBase64String(p.Mask));
                using var codec=SKCodec.Create(data);
                if(codec==null||codec.EncodedFormat!=SKEncodedImageFormat.Png ||codec.Info.Width>3200||codec.Info.Height>3200||
                  (area+=(long)codec.Info.Width*codec.Info.Height)>24_000_000)throw new InvalidDataException("图标格式错误或图片过大");
            }
        }
        if(t.Approved&&t.Elements.Any(p=>p.NeedsReview))throw new InvalidDataException("含待核对对象，不能标为已审核模板");
    }
    public static void CheckSource(Layout t,Scan? source)
    {
        if(source==null)return;
        var labels=t.Elements.SelectMany(p=>new[]{p.Content,p.Prefix,p.Name}).Concat(t.Match.Values).Append(t.Title)
            .Select(Fields.Normal).ToArray();
        var identifiers=source.Values.Where(v=>v.Key is "imei1" or "imei2" or "sn" or "meid" or "eid").Select(v=>v.Value)
            .Concat(source.Codes.Where(b=>b.Type=="Code128").Select(b=>b.Text));
        foreach(var value in identifiers.Select(Fields.Normal).Where(s=>s.Length>=6).Distinct())
            if(labels.Any(text=>text.Contains(value,StringComparison.Ordinal)))
                throw new InvalidDataException("模板内发现照片中的单机号码。请把号码改成字段，并检查对象名称和商品规格。");
    }
    public static void WriteJson<T>(string path,T value)
    {
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllText(temp,JsonSerializer.Serialize(value,Json),new UTF8Encoding(false));File.Move(temp,path,true);}
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
    public static void Export(Layout t,string path)
    {
        Validate(t);
        WriteJson(path,t);
    }
    public Layout Save(Layout value,bool newCopy)
    {
        var t=value.Copy();
        if(newCopy){t.Id=Guid.NewGuid().ToString("N");t.Revision=1;}
        var old=Find(t.Id);
        if(old!=null&&Removed.Contains(old))throw new InvalidOperationException("请先在模板库的「已移除」中恢复此模板，或另存为副本。");
        if(old!=null)t.Revision=old.Revision+1;
        Validate(t);
        var path=Path.Combine(TemplatePath,$"{t.Id}-{t.Revision:000000}.tlabel");
        if(File.Exists(path))throw new IOException("版本号已存在，请重新打开程序后再试。");
        WriteJson(path,t);
        if(old==null)Templates.Insert(0,t);
        else Templates[Templates.IndexOf(old)]=t;
        return t;
    }
}
