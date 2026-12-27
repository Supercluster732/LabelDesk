using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using OpenCvSharp;
namespace LabelDesk.Vision;

// PP-OCRv4 mobile: DB text detector followed by CTC decoding of Chinese and Latin text.
public sealed class Ocr : IDisposable
{
    private readonly InferenceSession detector, reader;
    private readonly string[] alphabet;
    public Ocr()
    {
        using var opt=new SessionOptions{InterOpNumThreads=1,IntraOpNumThreads=Math.Clamp(Environment.ProcessorCount/3,1,4),
            EnableCpuMemArena=false, EnableMemoryPattern=false, GraphOptimizationLevel=GraphOptimizationLevel.ORT_ENABLE_ALL};
        InferenceSession Load(string part) => new(Path.Combine(AppContext.BaseDirectory,"assets","ocr","ch_PP-OCRv4_"+part+"_infer.onnx"),opt);
        detector=Load("det");
        reader=Load("rec");
        string dict=reader.ModelMetadata.CustomMetadataMap["character"];
        alphabet=["",..dict.TrimEnd('\n').Split('\n').Select(x=>x.TrimEnd('\r'))," "];
    }
    public void Dispose(){detector.Dispose();reader.Dispose();}
    private static unsafe DenseTensor<float> Input(Mat source,int width,int height,bool detection)
    {
        var tensor=new DenseTensor<float>(new[]{1,3,height,width});
        var span=tensor.Buffer.Span;
        int n=width*height;
        float[] means=detection?[.485f,.456f,.406f]:[.5f,.5f,.5f];
        float[] scales=detection?[.229f,.224f,.225f]:[.5f,.5f,.5f];
        int rows=source.Rows,cols=source.Cols;
        for(int y=0;y<rows;y++)
        {
            byte* row=(byte*)source.Ptr(y);
            for(int x=0;x<cols;x++)
            {
                int i=y*width+x;
                for(int c=0;c<3;c++)span[i+n*c]=(row[3*x+c]/255f-means[c])/scales[c];
            }
        }
        return tensor;
    }
    private static IDisposableReadOnlyCollection<DisposableNamedOnnxValue> Predict(InferenceSession model,DenseTensor<float> data)
        =>model.Run([NamedOnnxValue.CreateFromTensor(model.InputNames[0],data)]);
    public (string Text,double Score) Recognize(Mat crop)
    {
        if(crop.Empty()||crop.Width<3||crop.Height<3)return ("",0);
        int w=Math.Clamp((int)Math.Ceiling(48d*crop.Width/crop.Height),8,1280);
        using Mat resize=crop.Resize(new Size(w,48),0,0,InterpolationFlags.Cubic);
        using var raw=Predict(reader,Input(resize,Math.Max(w,160),48,false));
        var result=raw.First().AsTensor<float>();
        int duration=result.Dimensions[1],len=result.Dimensions[2],previous=-1,count=0;
        if(len!=alphabet.Length)throw new InvalidDataException($"OCR 字典长度不符 ({len}/{alphabet.Length})");
        var values=((DenseTensor<float>)result).Buffer.Span;
        double sum=0;
        var text=new StringBuilder();
        for(int t=0;t<duration;t++)
        {
            var frame=values.Slice(t*len,len);
            int index=System.Numerics.Tensors.TensorPrimitives.IndexOfMax(frame);
            if(index!=0&&index!=previous){text.Append(alphabet[index]);sum+=frame[index];count++;}
            previous=index;
        }
        return (text.ToString().Trim(),sum/Math.Max(1,count));
    }
    public List<TextLine> Read(Mat bgr, double mmWidth,double mmHeight, CancellationToken token)
    {
        var pixels=Math.Max(bgr.Width,bgr.Height);
        double scale=Math.Clamp(pixels,800,1408)/(double)pixels;
        int W=Math.Max(32,(int)Math.Round(bgr.Width*scale/32)*32);
        int H=Math.Max(32,(int)Math.Round(bgr.Height*scale/32)*32);
        using Mat tmp=bgr.Resize(new Size(W,H),0,0,InterpolationFlags.Linear);
        using var raw=Predict(detector,Input(tmp,W,H,true));
        var heat=((DenseTensor<float>)raw.First().AsTensor<float>()).Buffer.Span;
        if(heat.Length!=W*H)throw new InvalidDataException("OCR 检测图尺寸异常");
        using Mat mask=new(H,W,MatType.CV_8UC1);
        unsafe
        {
            var buf=new Span<byte>(mask.DataPointer,W*H);
            for(int i=0;i<heat.Length;i++)buf[i]=heat[i]>.30? (byte)255:(byte)0;
        }
        Cv2.FindContours(mask,out Point[][] contours,out _,RetrievalModes.External,ContourApproximationModes.ApproxSimple);
        List<TextLine> lines=[];
        foreach(var contour in contours.OrderByDescending(a=>Cv2.ContourArea(a)).Take(180))
        {
            token.ThrowIfCancellationRequested();
            var r=Cv2.BoundingRect(contour);
            if(r.Width<4||r.Height<4||r.Width<r.Height*.23||r.Height>H*.33)continue;
            double pad=Math.Min(r.Height,r.Width)*.56;
            double x=(r.X-pad)*bgr.Width/W,y=(r.Y-pad)*bgr.Height/H;
            Rect z=new Rect((int)x,(int)y,(int)Math.Ceiling((r.Width+2*pad)*bgr.Width/W),(int)Math.Ceiling((r.Height+2*pad)*bgr.Height/H)) & new Rect(0,0,bgr.Width,bgr.Height);
            if(z.Width<3||z.Height<3) continue;
            using Mat roi=new(bgr,z);
            var (s,confidence)=Recognize(roi);
            if(s.Length==0||confidence<.40)continue;
            var region=new Mark(z.X*mmWidth/bgr.Width,z.Y*mmHeight/bgr.Height,z.Width*mmWidth/bgr.Width,z.Height*mmHeight/bgr.Height);
            lines.Add(new(s,confidence,region));
        }
        return lines.OrderBy(l=>l.Region.CY).ToList();
    }
}
