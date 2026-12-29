using LabelDesk;
using LabelDesk.Vision;
using LabelDesk.Printing;
using OpenCvSharp;

static class Reference
{
    // Build-time only. Measured on the rectified 75 x 50 mm photograph. Never
    // use the unit numbers from the measurement session as template defaults.
    public static Layout Make(Mat image)
    {
        var t=new Layout{Id="29ab41bad47349279106d37fc9150522",Title="华为畅享 100 Pro Max",Revision=5,Approved=true,SnLength=16,
            Match=new(){["name"]="华为畅享 100 Pro Max",["model"]="YEW-AL80",["capacity"]="256GB",["color"]="雪域白",["network"]="全网通版",
                ["cmiit"]="26C44HW2T206",["standard"]="Q/DKBA 2529-2026"}};
        var sample=t.Sample();sample["date"]="2026.09";
        var es=t.Elements;
        const string face="HarmonyOS Sans SC";
        void Bar(string label,string key,double y,double w,double captionX,double captionY,double nativeX,double nativeY,double x=2.20)=>
            es.Add(new(){Name=label,Kind=Kind.Code128,Content="{"+key+"}",Prefix=label+":",CaptionX=captionX,CaptionY=captionY,
                RasterCaptionInsetMm=.167,NativeFit=new(nativeX,nativeY,.010),X=x,Y=y,W=w,H=4.94,TextMm=1.754,Font=face});
        // The first three numbers are the independent renderer's x, y and em.
        // The second set records the fitted BarTender text origin and size in
        // twentieths of a point. Retain *relative* nudges so dragging still works.
        void Text(string name,string content,double x,double y,double em,double nativeX,double nativeY,int twips,
                  double w,double h=1.9,bool center=false,bool box=false)
        {
            var p=new Element{Font=face,Name=name,Content=content,X=x,Y=y,W=w,H=h,TextMm=em,Center=center,Frame=box,Stroke=.14};
            var (rawX,rawY,_)=RecordWriter16.TextOrigin(p,p.Resolve(sample));
            p.NativeFit=new(Math.Round(nativeX-rawX,4),Math.Round(nativeY-rawY,4),Math.Round(twips*25.4/1440-em,5));
            es.Add(p);
        }
        void Icon(string name,double x,double y,double w,double h,Rect crop)=>es.Add(new(){Kind=Kind.Image,Name=name,X=x,Y=y,W=w,H=h,
            Vector=name=="CCC"?"ccc":"efup20",Mask=Convert.ToBase64String(Symbols.Png(name=="CCC"?"ccc":"efup20",Render.Px(w)*2,Render.Px(h)*2)),
            Fingerprint=Masks.Fingerprint(image,crop)});

        Bar("IMEI1","imei1",2.36,34.2,.34,-.03,-.21,-.03);
        Bar("S/N","sn",10.17,36.1,.28,-.01,-.05,-.03,2.15);
        Bar("IMEI2","imei2",18.00,34.2,.40,-.05,-.18,-.01);
        es.Add(new(){Kind=Kind.Ean13,Name="商品条码",Content="{ean}",X=44.53,Y=2.40,W=28.3,H=9.85,Dots=7,TextMm=1.76,Font=face});
        Text("产品类别","数字移动电话机",42.291,15.621,1.750,42.291,15.621,99,17,1.92);
        Text("演示标识","{demo}",64.421,15.409,1.740,64.855,15.579,99,7.78,2.21,true,true);
        Text("网络版本","{network}",64.939,18.119,1.746,65.278,18.161,99,7.65,2,true);
        Text("品名","{name}",42.164,18.415,1.752,41.952,18.415,100,22.25,1.94);
        Text("容量","{capacity}",42.164,20.743,1.756,42.037,20.659,100,12,1.86);
        Text("颜色","颜色:{color}",42.079,22.818,1.748,42.079,22.818,99,27);
        // Separate the printed field name from the value so a change of script
        // does not shift the value to the right or change the baseline.
        Text("型号标头","型号:",42.164,25.188,1.722,42.122,25.273,97,4.1,2);
        Text("型号","{model}",46.270,25.188,1.766,46.228,25.231,100,24,2);
        Text("CMIIT 标头","CMIIT ID:",42.122,27.517,1.738,42.079,27.559,99,7.15,2);
        Text("CMIIT ID","{cmiit}",49.276,27.559,1.762,49.149,27.559,100,22,2);
        Text("执行标准标头","执行标准:",42.079,30.141,1.758,42.079,30.226,99,7.57,2);
        Text("执行标准","{standard}",49.657,30.311,1.762,49.530,30.184,100,23,2);
        Text("进网许可","本产品已获进网许可",42.079,33.020,1.754,42.079,33.105,99,29,2);

        Text("制造商","华为终端有限公司",1.990,31.030,1.758,1.990,31.073,99,16.15);
        Text("产地","中国制造",18.881,31.115,1.748,18.711,31.073,99,10);
        Text("地址","广东省东莞市松山湖园区新城路2号",1.990,33.105,1.752,2.074,33.147,99,38);
        Text("热线标头","消费者服务热线:",1.990,35.052,1.750,1.870,35.137,100,12.85,2);
        Text("热线","950800",14.817,35.094,1.758,14.732,35.094,100,8,2);
        Text("网址标头","网址:",2.117,37.084,1.742,1.905,37.169,100,4.10,2);
        Text("网址","https://consumer.huawei.com/cn",6.223,37.211,1.754,6.350,37.084,99,32,2);
        Text("商城标头","华为商城:",2.032,39.158,1.742,1.863,39.158,100,7.54,2);
        Text("商城","www.vmall.com",9.440,39.116,1.762,9.313,39.116,100,16,2);
        Text("查验标头","进网许可标志查验网址:",1.990,41.190,1.746,1.990,41.275,99,18.03,2);
        Text("查验网址","https://jwxk.miit.gov.cn",19.939,41.233,1.746,19.939,41.106,99,20,2);
        Text("销售范围","仅限中国大陆境内销售与维保",1.990,43.180,1.748,1.990,43.222,99,37.5,1.92);
        Text("销售范围 · EN","Only for sale and warranty in the Chinese mainland",2.117,45.170,1.736,2.074,45.043,99,42,2.04);
        Icon("CCC",41.42,37.01,10.5,7.98,new Rect(494,442,132,100));
        Icon("环保使用期限 20",52.36,36.95,9.08,8.32,new Rect(626,440,113,106));
        es.Add(new(){Kind=Kind.Triangle,Name="合格三角",X=62.00,Y=34.32,W=11.42,H=10.25,Stroke=.29});
        Text("合","合",66.379,36.872,1.706,66.802,36.915,97,2.55,1.9,true);
        Text("格","格",66.379,38.904,1.686,66.760,38.904,99,2.55,1.9,true);
        Text("合格日期","{date}",64.304,41.825,1.740,64.601,41.783,100,7.15,1.88,true);
        t.FontVersions=Render.FontVersions(t);
        return t;
    }
}
