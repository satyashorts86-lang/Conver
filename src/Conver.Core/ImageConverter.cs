namespace Conver.Core;

/// <summary>Images through ImageMagick.</summary>
public static class ImageConverter
{
    static readonly string[] MultiFrame = { "gif", "webp", "tiff", "tif" };

    public static async Task<List<string>> Args(ImageOptions o, string input, string output, bool forPreview = false)
    {
        var inExt = Formats.Ext(input); var fmt = o.Format.ToLowerInvariant();
        var a = new List<string>();
        if (inExt is "svg" or "pdf" or "eps") a.AddRange(new[] { "-density", "200" });
        if (inExt is "svg") a.AddRange(new[] { "-background", "none" });
        bool keepFrames = inExt == "gif" && MultiFrame.Contains(fmt);
        a.Add(keepFrames ? input : input + "[0]");
        if (keepFrames) a.Add("-coalesce");
        a.Add("-auto-orient");
        if (o.Background is "transparent" or "color")
        {
            var info = await Probe.Image(input);
            int w = (info?.Width ?? 1) - 1, h = (info?.Height ?? 1) - 1;
            a.AddRange(new[] { "-alpha", "set", "-fuzz", Math.Clamp(o.BackgroundFuzz, 0, 60) + "%", "-fill", "none" });
            foreach (var (x, y) in new[] { (0, 0), (w, 0), (0, h), (w, h) }) a.AddRange(new[] { "-draw", $"alpha {x},{y} floodfill" });
            if (o.Background == "color") a.AddRange(new[] { "-background", o.BackgroundColor, "-alpha", "remove", "-alpha", "off" });
        }
        if (o.Rotate != 0) a.AddRange(new[] { "-rotate", o.Rotate.ToString() });
        if (o.FlipV) a.Add("-flip");
        if (o.FlipH) a.Add("-flop");
        if (o.ScalePercent > 0 && o.ScalePercent != 100) a.AddRange(new[] { "-filter", "Lanczos", "-resize", o.ScalePercent + "%" });
        else if (o.Width > 0 || o.Height > 0)
        {
            var geo = o.Width > 0 && o.Height > 0 ? $"{o.Width}x{o.Height}{(o.KeepAspect ? "" : "!")}" : o.Width > 0 ? $"{o.Width}" : $"x{o.Height}";
            a.AddRange(new[] { "-filter", "Lanczos", "-resize", geo });
        }
        if (o.Colorspace is "sRGB" or "CMYK" or "Gray") a.AddRange(new[] { "-colorspace", o.Colorspace });
        if (!string.IsNullOrWhiteSpace(o.IccProfile) && File.Exists(o.IccProfile)) a.AddRange(new[] { "-profile", o.IccProfile });
        if (o.Dpi > 0) a.AddRange(new[] { "-units", "PixelsPerInch", "-density", o.Dpi.ToString() });
        if (o.Strip) a.Add("-strip");
        if (fmt is "jpg" or "jpeg" or "bmp" or "pdf" && o.Background != "transparent") a.AddRange(new[] { "-background", "white", "-alpha", "remove", "-alpha", "off" });
        switch (fmt)
        {
            case "jpg": case "jpeg": case "webp": case "heic": case "heif": case "avif": case "jp2":
                a.AddRange(new[] { "-quality", Math.Clamp(o.Quality, 1, 100).ToString() }); break;
            case "png": a.AddRange(new[] { "-quality", "95" }); break;
            case "tif": case "tiff": a.AddRange(new[] { "-compress", "LZW" }); break;
            case "ico": a.AddRange(new[] { "-background", "none", "-resize", "256x256>", "-define", "icon:auto-resize=256,128,64,48,32,16" }); break;
            case "dds": a.AddRange(new[] { "-define", "dds:compression=dxt5" }); break;
            case "gif": if (keepFrames) a.AddRange(new[] { "-layers", "Optimize" }); break;
        }
        if (o.Threads > 0) a.InsertRange(0, new[] { "-limit", "thread", o.Threads.ToString() });
        var coder = fmt switch { "jpg" => "jpeg", "tif" => "tiff", "heif" => "heic", _ => fmt };
        a.Add(coder + ":" + output);
        return a;
    }

    /// <summary>SVG is a vector format: ImageMagick cannot vectorize, so the picture is stored as an embedded PNG inside a valid SVG.</summary>
    public static void WrapSvg(string pngPath, string svgPath, int w, int h)
    {
        var b64 = Convert.ToBase64String(File.ReadAllBytes(pngPath));
        File.WriteAllText(svgPath, $"<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" width=\"{w}\" height=\"{h}\" viewBox=\"0 0 {w} {h}\">\n<image width=\"{w}\" height=\"{h}\" xlink:href=\"data:image/png;base64,{b64}\"/>\n</svg>\n");
    }

    /// <summary>Several images → animated GIF or one PDF (all frames brought to one size).</summary>
    public static async Task<List<string>> SequenceArgs(ImageOptions o, List<string> inputs, string output, bool pdf)
    {
        int W = o.Width, H = o.Height;
        if (W == 0 || H == 0)
        {
            var first = await Probe.Image(inputs[0]);
            if (first != null)
            {
                if (W == 0 && H == 0) { W = pdf ? first.Width : Math.Min(first.Width, 800); H = (int)Math.Round(W * (double)first.Height / first.Width); }
                else if (W == 0) W = (int)Math.Round(H * (double)first.Width / first.Height);
                else H = (int)Math.Round(W * (double)first.Height / first.Width);
            }
            else { W = 800; H = 600; }
        }
        var a = new List<string>();
        if (!pdf) a.AddRange(new[] { "-delay", Math.Max(2, o.GifDelay / 10).ToString(), "-loop", "0" });
        foreach (var i in inputs)
        {
            a.Add("(");
            a.AddRange(new[] { i + "[0]", "-auto-orient", "-resize", $"{W}x{H}", "-background", pdf ? "white" : "black", "-gravity", "center", "-extent", $"{W}x{H}" });
            if (pdf) a.AddRange(new[] { "-alpha", "remove", "-alpha", "off" });
            a.Add(")");
        }
        if (pdf) a.AddRange(new[] { "-quality", Math.Clamp(o.Quality, 1, 100).ToString(), "-units", "PixelsPerInch", "-density", (o.Dpi > 0 ? o.Dpi : 150).ToString(), "pdf:" + output });
        else a.AddRange(new[] { "-layers", "Optimize", "gif:" + output });
        return a;
    }
}
