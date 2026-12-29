namespace LabelDesk.Printing;

internal static class PngOutput
{
    // Both the editor and the work queue export the validated 600 dpi page,
    // never a capture of the zoomed canvas or the overlaid photograph.
    internal static void Write(Layout layout,Values values,string path)
    {
        if(!string.Equals(Path.GetExtension(path),".png",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("请以 .png 为扩展名保存图片。");
        var raster=Render.Make(layout,values);
        if(raster.Errors.Count!=0)throw new InvalidDataException(string.Join("；",raster.Errors.Distinct()));
        File.WriteAllBytes(path,raster.Png());
    }
}
