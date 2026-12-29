using OpenCvSharp;
using LabelDesk.Printing;
namespace LabelDesk.Vision;

public sealed class Analyzer : IDisposable
{
    private readonly Lazy<Ocr> engine=new(()=>new Ocr());
    public void Dispose(){if(engine.IsValueCreated)engine.Value.Dispose();}
    static readonly Regex sn=new(@"^(?:S[/\\]?[NＮ]|序列号|SN号|SerialNo\.?)[:.：-]*(.+)$",RegexOptions.IgnoreCase);
    static readonly Regex imei=new(@"^(?:[I1!l|]ME[I1!L|/]|IME|ME[I1L](?=[12][.:：#-])|移动设备识别码)([12]?)[.:：#-]*([A-Z\d]{12,17})$",RegexOptions.IgnoreCase);
    static readonly Regex capacity=new(@"^(?:(?:内存|容量|存储|存储容量|ROM|版本)[:：]?)?((?:[0-9]+(?:GB|G|TB|T)?\+)?[0-9]+(?:GB|G|TB|T))$",RegexOptions.IgnoreCase);
    static readonly Regex modelPattern=new(@"^(?:型号|产品型号|机型|Model(?:No\.?)?)[:：]?(.+)$",RegexOptions.IgnoreCase);
    static readonly Regex product=new(@"^(?:华为|荣耀|HUAWEI|HONOR|小米|红米|Redmi|Xiaomi|OPPO|vivo|realme|魅族|iPhone|iPad|Apple|三星|Galaxy|一加|中兴|努比亚|真我|IQOO|畅享|nova|麦芒|摩托罗拉|moto|联想|产品名称|产品名|品名|名称)",RegexOptions.IgnoreCase);

    public Scan Read(string file,IReadOnlyList<Layout> library,Layout? forced=null,double width=0,double height=0,
        double[]? corners=null,int turns=0,CancellationToken token=default)
        =>ReadCore(file,library,forced,width,height,corners,turns,token,corners==null&&turns==0);

    Scan ReadCore(string file,IReadOnlyList<Layout> library,Layout? forced,double width,double height,
        double[]? corners,int turns,CancellationToken token,bool orient)
    {
        var s=new Scan{File=file,Turns=turns,ManualCorners=corners!=null};
        using var photo=Geometry.Load(file,turns);
        using var gray=photo.CvtColor(ColorConversionCodes.BGR2GRAY);
        List<ReadCode> raw=Codecs.Locate(gray);
        if(orient)
        {
            if(raw.Count<2)
            {
                using var r=new Mat();Cv2.Rotate(gray,r,RotateFlags.Rotate90Clockwise);
                var alt=Codecs.Locate(r);
                if(alt.Count>raw.Count)
                {
                    s.Turns=1;Geometry.Rotate(photo,1);Geometry.Rotate(gray,1);raw=alt;
                }
            }
            if(raw.Count>0 && UpsideDown(gray,raw))
            {
                s.Turns=(s.Turns+2)%4; Geometry.Rotate(photo,2);Geometry.Rotate(gray,2);raw=Codecs.Locate(gray);
            }
        }
        token.ThrowIfCancellationRequested();
        var candidate=forced??library.FirstOrDefault(t=>raw.Any(b=>b.Type=="EAN13"&&t.Match.GetValueOrDefault("ean")==b.Text))
                              ??library.FirstOrDefault(t=>t.Approved&&t.Elements.Count(p=>p.Barcode)==raw.Count&&
                                  library.Where(u=>u.Approved&&u.Elements.Count(p=>p.Barcode)==raw.Count)
                                      .Select(u=>(u.Width,u.Height)).Distinct().Count()==1);
        s.Width=width>0?width:candidate?.Width??75;
        s.Height=height>0?height:candidate?.Height??50;
        if(s.Width is <10 or >106 || s.Height is <8 or >300) throw new InvalidDataException("不支持的标签宽高");
        if(corners==null)
        {
            corners=Geometry.Find(gray,raw,s.Width/s.Height,out var fit,s.Width);
            s.BorderFound=fit || Math.Abs((double)gray.Width/gray.Height-s.Width/s.Height)<.035&&corners.SequenceEqual(Geometry.Full);
        }
        else s.BorderFound=true;
        s.Corners=corners;
        using var aligned=Geometry.Rectify(photo,corners,s.Width,s.Height);
        using var rectified=PhotoContrast.Positive(aligned,s);
        using var bw=rectified.CvtColor(ColorConversionCodes.BGR2GRAY);
        s.Aligned=Geometry.Jpg(aligned,98);
        using(var thumb=aligned.Resize(new Size(154,Math.Max(20,(int)(154*s.Height/s.Width))),0,0,InterpolationFlags.Area))
            s.Thumbnail=Geometry.Jpg(thumb);
        var codes=Codecs.Locate(bw);
        codes.AddRange(Codecs.LocateQr(bw));
        s.Codes=codes.Select(b=>b with{Region=new(b.Region.X*s.Width/bw.Width,b.Region.Y*s.Height/bw.Height,
            b.Region.W*s.Width/bw.Width,b.Region.H*s.Height/bw.Height)}).ToList();
        // Retain codes reliably decoded before resampling. Match them by projected position, never by numerical order.
        using var transform=Cv2.GetPerspectiveTransform(Geometry.Points(corners,photo),
            [new Point2f(0,0),new Point2f((float)s.Width,0),new Point2f((float)s.Width,(float)s.Height),new Point2f(0,(float)s.Height)]);
        foreach(var b in raw)
        {
            var r=b.Region;
            var projected=Cv2.PerspectiveTransform(new[]{new Point2f((float)r.X,(float)r.Y),new Point2f((float)(r.X+r.W),(float)(r.Y+r.H))},transform);
            Mark region=new(projected[0].X,projected[0].Y,projected[1].X-projected[0].X,projected[1].Y-projected[0].Y);
            if(region.CX<0||region.CX>s.Width||region.CY<0||region.CY>s.Height)continue;
            if(!s.Codes.Any(x=>x.Text==b.Text && Math.Abs(x.Region.CY-region.CY)<r.H*.06+1))s.Codes.Add(b with {Region=region});
        }
        token.ThrowIfCancellationRequested();
        s.Lines=engine.Value.Read(aligned,s.Width,s.Height,token);
        // Above-bar and side captions invalidate an orientation guess based on
        // ink density. Use readable field titles and bar data to resolve it.
        static double Evidence(Scan p)=>p.Lines.Where(l=>l.Score>.8).Sum(l=>
            p.Codes.Any(c=>Fields.Normal(l.Text).EndsWith(c.Text,StringComparison.Ordinal))?4:Key(l.Text)!=null?2:.25);
        if(orient&&Evidence(s)<2&&s.Codes.Count>0)
        {
            var other=ReadCore(file,library,forced,width,height,null,(s.Turns+2)%4,token,false);
            if(Evidence(other)>Evidence(s)+1)return other;
        }
        PhotoText.Refine(s);
        PhotoCodes.Reconcile(s,bw,aligned);
        Parse(s);
        var matched=forced??Match(s,library);
        if(matched!=null && forced==null && width==0 && (matched.Width!=s.Width||matched.Height!=s.Height))
            return Read(file,library,matched,matched.Width,matched.Height,s.ManualCorners?corners:null,s.ManualCorners?s.Turns:0,token);
        if(forced!=null&&!Compatible(s,forced))
            s.Notes.Add("照片与所选模板的版式有差异，已保留模板。请对照原图核对条码和文字");
        if(matched!=null)Bind(s,matched,rectified,bw);
        else s.Uncertain=true;
        if(!s.BorderFound)s.Notes.Add("纸边未可靠定位，请核对四角和内容");
        s.Check(matched);
        return s;
    }
    static bool UpsideDown(Mat gray,List<ReadCode> codes)
    {
        // Caption strips typically contain more ink below than above the linear symbols.
        using var grad=gray.Sobel(MatType.CV_16S,1,0);
        using var abs=new Mat();Cv2.ConvertScaleAbs(grad,abs);
        double Vote(Mark b,bool down)
        {
            int h=(int)Math.Clamp(b.H*.39,8,54);
            var box=Geometry.Clip(new((int)b.X,(int)(down?b.Y+b.H+1:b.Y-h-1),(int)b.W,h),gray);
            if(box.Width<8||box.Height<4)return 0;
            using var strip=new Mat(abs,box);return Cv2.Mean(strip).Val0;
        }
        var score=codes.Sum(b=>Math.Clamp(Vote(b.Region,true)-Vote(b.Region,false),-35,35));
        return score< -codes.Count*7;
    }
    public static string? Key(string line)
    {
        string text=Fields.Normal(line);
        var im=imei.Match(Regex.Replace(line.Normalize(NormalizationForm.FormKC),@"\s",""));
        if(im.Success)
        {
            // A bare IMEI may itself begin with 1 or 2. Never use that digit as a slot.
            string slot=im.Groups[1].Value;
            if(slot==""||im.Groups[2].Value.Length!=15)return null;
            return "imei"+slot;
        }
        if(sn.IsMatch(text))return "sn";
        if(Regex.IsMatch(text,@"^ME[I1L]D[A-F0-9]{14}$"))return "meid";
        if(Regex.IsMatch(text,@"^E[I1L]D[0-9]{26,34}$"))return "eid";
        if(text.StartsWith("处理器")&&text.Length>3)return "processor";
        if(text.StartsWith("机身内存")||capacity.IsMatch(text))return "capacity";
        if(modelPattern.IsMatch(text))return "model";
        if(Regex.IsMatch(text,"^(?:机身)?(?:颜色|色彩|COLOR|COLOUR)"))return "color";
        if(Regex.IsMatch(text,@"^(?:生产日期|合格日期|日期|制造日期|出厂日期)?20[0-9]{2}[./-][0-9]{2}(?:[./-][0-9]{2})?$"))return "date";
        if(text.Contains("演示")||text.Contains("展示样机"))return "demo";
        if(text.Contains("全网通")||text=="移动版"||text=="联通版")return "network";
        if(Regex.IsMatch(text,@"^CM[!I1L|]{1,3}T"))return "cmiit";
        if(text.StartsWith("执行标准"))return "standard";
        if(product.IsMatch(text)&&!Regex.IsMatch(text,"商城|终端|公司|地址|网址|有限|热线|制造商|网站|服务|技术|官网|商店|保修|注册|官方|WWW"))return "name";
        return null;
    }
    static string ValueOf(string line,string key)
    {
        string text=Fields.Normal(line);
        return key switch
        {
            "imei1" or "imei2"=>imei.Match(Regex.Replace(line.Normalize(NormalizationForm.FormKC),@"\s","")).Groups[2].Value.ToUpperInvariant(),
            "sn"=>sn.Match(text).Groups[1].Value,
            "meid"=>text[4..],
            "eid" or "processor"=>text[3..],
            "capacity"=>text.StartsWith("机身内存")?text[4..]:capacity.Match(text).Groups[1].Value,
            "color"=>Regex.Replace(text,"^(?:机身)?(?:颜色|色彩|COLOR|COLOUR)",""),
            "model"=>modelPattern.Match(text).Groups[1].Value,
            "date"=>Regex.Replace(text,"^[^0-9]+",""),
            "demo" or "network"=>line.Trim(),
            "cmiit"=>Regex.Replace(text,@"^CM[!I1L|]{1,3}T(?:[!I1L|]D)?",""),
            "standard"=>Regex.Replace(text,"^执行标准",""),
            "name"=>Regex.Replace(line.Trim(),@"^(?:产品名称|产品名|品名|名称)[:：]?",""),
            _=>line
        };
    }
    static void Parse(Scan s)
    {
        foreach(var line in s.Lines)
        {
            var key=Key(line.Text);
            if(key==null)continue;
            string value=ValueOf(line.Text,key);
            if(s.Values.TryGetValue(key,out var old)&&old!=value)
            {
                s.Alerts[key]=Fields.Label(key)+" 在照片中有多个候选";continue;
            }
            s.Values[key]=value;
            s.Regions[key]=line.Region;
            if(line.Review||line.Score<.90)s.Alerts[key]=Fields.Label(key)+" 文字识别可信度较低";
        }
        foreach(var b in s.Codes)
        {
            string? key=Slot(s,b);
            if(key==null)continue;
            AcceptCode(s,b,key);
        }
    }
    static void AcceptCode(Scan s,ReadCode b,string key)
    {
        bool had=s.Values.TryGetValue(key,out var printed);
        if(had&&printed!=b.Text)
            s.Alerts[key]=Fields.Label(key)+" 条码和明文不一致，请对照原图";
        if(b.PatternOnly)s.Alerts[key]=Fields.Label(key)+" 明文与条纹相符，但未能独立解码，请核对";
        s.Values[key]=b.Text;
        if(!s.Regions.ContainsKey(key)||key=="ean")s.Regions[key]=b.Region;
    }
    public static string? Slot(Scan s,ReadCode b)
    {
        if(b.Type=="EAN13")return "ean";
        if(b.Type=="QR")return null;
        var r=b.Region;
        var exact=s.Lines.Where(l=>l.Score>.75&&Fields.Normal(l.Text).EndsWith(b.Text,StringComparison.Ordinal)&&
            (Key(l.Text) is "imei1" or "imei2" or "sn" or "meid" or "eid")&&
            l.Region.CY>r.Y-4&&l.Region.CY<r.Y+r.H+4&&
            l.Region.X<r.X+r.W+9&&l.Region.X+l.Region.W>r.X-9).ToList();
        if(exact.Count==1)return Key(exact[0].Text);
        var below=s.Lines.Where(l=>l.Region.CY>r.Y+r.H-.5&&l.Region.CY<r.Y+r.H+Math.Max(3,r.H*.55)
            &&l.Region.CX>=r.X-.6&&l.Region.CX<=r.X+r.W+.6).OrderBy(l=>l.Region.CY).ToList();
        foreach(var l in below)
        {
            string? k=Key(l.Text);
            if(k is "imei1" or "imei2" or "sn" or "meid" or "eid"){
                if(s.Codes.Any(c=>c!=b&&Fields.Normal(l.Text).EndsWith(c.Text,StringComparison.Ordinal)))continue;
                return k;
            }
        }
        return s.Values.Where(p=>p.Key is "imei1" or "imei2" or "sn" or "meid" or "eid").FirstOrDefault(p=>p.Value==b.Text).Key;
    }
    internal static Mark? PanelFor(Scan scan,ReadCode code)
    {
        var r=code.Region;
        return !scan.DarkBackground?null:scan.Panels.FirstOrDefault(p=>p.W>r.W*.7&&
            r.CX>=p.X&&r.CX<=p.X+p.W&&r.CY>=p.Y&&r.CY<=p.Y+p.H);
    }

    // A product number identifies a product, not a print layout. Positions
    // and field identities must agree before reusing a calibrated template.
    internal static bool Compatible(Scan s,Layout t)
    {
        if(t.DarkBackground!=s.DarkBackground||s.Width<=0||s.Height<=0)return false;
        var queue=t.Elements.Where(p=>p.Barcode).ToList();
        if(queue.Count!=s.Codes.Count)return false;
        foreach(var code in s.Codes)
        {
            var r=code.Region;
            string? slot=Slot(s,code);
            double cx=r.CX*t.Width/s.Width,cy=r.CY*t.Height/s.Height;
            var item=queue.Where(p=>p.Kind==KindOf(code)&&
                Math.Abs(p.X+p.W/2-cx)<Math.Max(1.6,p.W*.12)&&
                Math.Abs(p.Y+p.H/2-cy)<Math.Max(1.3,p.H*.42)&&
                Math.Abs(p.W-r.W*t.Width/s.Width)<Math.Max(2,p.W*.22)&&
                (slot==null||p.Keys().Contains(slot)))
                .MinBy(p=>Math.Abs(p.Y+p.H/2-cy)+Math.Abs(p.X+p.W/2-cx));
            if(item==null)return false;
            // Dark sheets can independently reverse a single symbol while
            // keeping precisely the same sizes, positions and item number.
            if(s.DarkBackground&&(item.Panel!=null)!=(PanelFor(s,code)!=null))return false;
            if(item.Kind==Kind.Code128&&slot!=null)
            {
                var line=s.Lines.FirstOrDefault(a=>Key(a.Text)==slot);
                if(line!=null)
                {
                    bool below=line.Region.CY>=r.Y+r.H-.18&&line.Region.CY<=r.Y+r.H+3.2&&line.Region.X<=r.X+r.W;
                    if(below!=item.Caption&&!t.Elements.Any(p=>p.Kind==Kind.Text&&p.Keys().Contains(slot)&&
                        Math.Abs(p.Y+p.H/2-line.Region.CY*t.Height/s.Height)<1.4))return false;
                }
            }
            queue.Remove(item);
        }
        return true;
    }
    static Layout? Match(Scan s,IReadOnlyList<Layout> templates)
    {
        var scored=templates.Where(t=>t.Approved&&Compatible(s,t)).Select(t=>
        {
            int score=0;
            foreach(var k in t.Match.Keys)
            {
                if(!s.Values.TryGetValue(k,out var value))continue;
                bool same=Fields.Normal(value)==Fields.Normal(t.Match[k]);
                score+=k switch{"ean"=>same?120:-50,"model"=>same?70:-55,"name"=>same?45:-22,"color" or "capacity"=>same?6:-4,_=>same?3:0};
            }
            if(t.Elements.Count(p=>p.Barcode)==s.Codes.Count && s.Codes.Count>0)score+=5;
            return (t,score);
        }).OrderByDescending(a=>a.score).ToList();
        if(scored.Count==0||scored[0].score<40||scored.Count>1&&scored[0].score-scored[1].score<=5)return null;
        return scored[0].t;
    }
    static void Bind(Scan s,Layout t,Mat image,Mat gray)
    {
        s.MatchedId=t.Id;
        s.MatchedRevision=t.Revision;
        foreach(var pair in t.Match)
            if(s.Values.TryGetValue(pair.Key,out string? v)&&Fields.Normal(pair.Value)==Fields.Normal(v))s.Values[pair.Key]=pair.Value;
        List<ReadCode> used=[];
        foreach(var e in t.Elements.Where(e=>e.Barcode))
        {
            string? key=e.Keys().FirstOrDefault();
            if(key==null)continue;
            var near=s.Codes.Where(b=>!used.Contains(b)&&Math.Abs(b.Region.CY-(e.Y+e.H/2))<Math.Max(2,e.H*.55)
                && Math.Abs(b.Region.CX-(e.X+e.W/2))<e.W*.4 && KindOf(b)==e.Kind)
                .OrderBy(b=>Math.Abs(b.Region.CY-e.Y-e.H/2)).FirstOrDefault();
            var b=near??Codecs.InArea(gray,e,t.Width,t.Height);
            if(b==null||KindOf(b)!=e.Kind)
            {
                s.Alerts[key]=Fields.Label(key)+" 条码未解出，需核对明文";
                continue;
            }
            if(near==null)s.Codes.Add(b);
            used.Add(b);
            var slot=Slot(s,b);
            if(slot!=null&&slot!=key)
            {
                s.Alerts[key]=e.Name+" 与照片字段顺序不一致，请核对槽位";
                continue;
            }
            if(slot==null&&key is "imei1" or "imei2")s.Alerts[key]=e.Name+" 槽位依据位置推定，需核对";
            if(slot==null&&e.Caption&&key is "sn" or "meid" or "eid")s.Alerts[key]=e.Name+" 未能同时读出条码和明文，请核对";
            AcceptCode(s,b,key);
        }
        if(s.Codes.Any(c=>!used.Any(b=>b.Text==c.Text)))s.Notes.Add("照片中存在模板外的条码");
        foreach(var e in t.Elements)
        {
            var key=e.Keys().FirstOrDefault();
            var bounds=Mark.Of(e);
            if(e.Kind==Kind.Image&&e.Fingerprint!=null)
            {
                var finger=Masks.Fingerprint(image,Geometry.Pixels(bounds.Expand(.15,.15),image,t.Width,t.Height));
                if(Masks.Difference(finger,e.Fingerprint)>.17)s.Notes.Add(e.Name+" 图标与模板有差异");
            }
            if(e.Kind!=Kind.Text)continue;
            var near=s.Lines.Where(l=>Math.Abs(l.Region.CY-bounds.CY)<Math.Max(.9,bounds.H*.57) &&
                 l.Region.CX>=e.X-.6&&l.Region.CX<=e.X+e.W+.6).OrderBy(l=>Math.Abs(l.Region.CY-bounds.CY)+Math.Abs(l.Region.X-e.X)*.13).ToList();
            if(key!=null)
            {
                if(!s.Regions.ContainsKey(key))s.Regions[key]=bounds;
                if(!s.Values.ContainsKey(key)&&key=="demo")
                {
                    var box=Geometry.Pixels(bounds,gray,t.Width,t.Height);
                    using var patch=new Mat(gray,box);
                    Scalar mean=default,sd=default;
                    if(!patch.Empty())Cv2.MeanStdDev(patch,out mean,out sd);
                    if(near.Count==0&&mean.Val0>150&&sd.Val0<15)
                    {s.Values["demo"]="";s.Alerts["demo"]="照片未显示演示标识，请核对";}
                    else s.Alerts["demo"]="演示标识无法确认";
                }
                else if(!s.Values.ContainsKey(key)&&near.Count>0 && !Fields.Titles.ContainsKey(key))
                {
                    s.Values[key]=near[0].Text;
                    if(near[0].Score<.9)s.Alerts[key]=Fields.Label(key)+" 需要核对";
                }
                continue;
            }
            if(e.Content.Length<3||e.NeedsReview)continue;
            string PrintedText(string content)=>Regex.Replace(Fields.Normal(content).Replace(".","").Replace("/",""),
                @"^CM[!I1L|]{2}T[!I1L|]D","CMIITID");
            var reference=PrintedText(e.Content);
            var found=s.Lines.Where(l=>Math.Abs(l.Region.CY-bounds.CY)<Math.Max(.9,bounds.H*.57)&&
                  l.Region.X<e.X+e.W+.35&&l.Region.X+l.Region.W>e.X-.35)
                  .OrderBy(l=>l.Region.X).Select(a=>PrintedText(a.Text)).ToList();
            if(!found.Any(v=>v.Contains(reference))&&!string.Concat(found).Contains(reference))
                s.Notes.Add(e.Name+" 固定文字与模板不符或不清晰");
        }
    }
    public static Kind KindOf(ReadCode b)=>b.Type switch{"EAN13"=>Kind.Ean13,"QR"=>Kind.Qr,_=>Kind.Code128};
}
