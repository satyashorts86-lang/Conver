namespace Conver.Core;

/// <summary>Documents and e-books: picks the engine (or a chain of engines) that can do the conversion.</summary>
public static class DocConverter
{
    static readonly string[] Writer = { "doc", "docx", "docm", "dotx", "odt", "rtf", "txt", "html", "htm", "xhtml" };
    static readonly string[] Calc = { "xls", "xlsx", "xlsm", "ods", "csv", "tsv" };
    static readonly string[] Impress = { "ppt", "pptx", "pptm", "pps", "ppsx", "odp", "odg" };
    static readonly string[] PandocIn = { "md", "markdown", "docx", "odt", "html", "htm", "epub", "fb2", "rst", "tex", "org", "textile", "txt", "ipynb" };
    static readonly string[] PandocOut = { "docx", "odt", "rtf", "html", "md", "txt", "epub", "fb2", "pptx" };
    static readonly string[] CalibreIn = { "epub", "mobi", "azw3", "azw", "fb2", "pdf", "docx", "rtf", "txt", "html", "htm", "odt", "lit", "pdb", "cbz" };
    static readonly string[] CalibreOut = { "epub", "mobi", "azw3", "fb2", "pdf", "txt", "docx", "rtf" };
    static readonly string[] Images = { "jpg", "jpeg", "png", "webp", "bmp", "gif", "tif", "tiff", "heic", "heif", "avif", "jp2", "tga", "psd" };

    public record Step(string Engine, string From, string To);

    /// <summary>All possible plans (in order of preference). Empty = the conversion is not possible at all.</summary>
    public static List<List<Step>> Plans(string src, string dst)
    {
        var p = new List<List<Step>>();
        void Add(params Step[] s) => p.Add(s.ToList());
        if (src == dst) return p;
        bool W = Writer.Contains(src), C = Calc.Contains(src), I = Impress.Contains(src);
        if (src == "pdf")
        {
            if (dst is "png" or "jpg") Add(new Step("poppler", src, dst));
            if (dst == "txt") { Add(new Step("poppler", src, dst)); Add(new Step("calibre", src, dst)); }
            if (dst == "html") Add(new Step("poppler", src, dst));
            if (dst is "docx" or "odt" or "rtf" or "doc") { Add(new Step("soffice-pdf", src, dst)); Add(new Step("calibre", src, dst == "doc" ? "docx" : dst)); }
            if (dst is "epub" or "mobi" or "azw3" or "fb2") Add(new Step("calibre", src, dst));
            return p;
        }
        if (Images.Contains(src) && dst == "pdf") { Add(new Step("magick", src, dst)); return p; }
        if (W && dst is "pdf" or "docx" or "doc" or "odt" or "rtf" or "txt" or "html") Add(new Step("soffice", src, dst));
        if (C && dst is "pdf" or "xlsx" or "xls" or "ods" or "csv" or "html") Add(new Step("soffice", src, dst));
        if (I && dst is "pdf" or "pptx" or "ppt" or "odp") Add(new Step("soffice", src, dst));
        if (I && dst is "png" or "jpg") Add(new Step("soffice", src, "pdf"), new Step("poppler", "pdf", dst));
        if ((W || C) && dst is "png" or "jpg") Add(new Step("soffice", src, "pdf"), new Step("poppler", "pdf", dst));
        if (CalibreIn.Contains(src) && CalibreOut.Contains(dst) && (!W || dst is "epub" or "mobi" or "azw3" or "fb2")) Add(new Step("calibre", src, dst));
        if (PandocIn.Contains(src) && PandocOut.Contains(dst)) Add(new Step("pandoc", src, dst));
        if (PandocIn.Contains(src) && !W && dst is "pdf" or "doc") Add(new Step("pandoc", src, "docx"), new Step("soffice", "docx", dst));
        if (PandocIn.Contains(src) && dst is "mobi" or "azw3") Add(new Step("pandoc", src, "epub"), new Step("calibre", "epub", dst));
        if (src is "md" or "markdown" && dst is "png" or "jpg") Add(new Step("pandoc", src, "docx"), new Step("soffice", "docx", "pdf"), new Step("poppler", "pdf", dst));
        return p;
    }

    static string EngineKey(string e) => e switch { "soffice-pdf" => "soffice", _ => e };
    public static List<Step> Choose(string src, string dst, out string missing)
    {
        missing = null;
        var plans = Plans(src, dst);
        if (plans.Count == 0) return null;
        foreach (var plan in plans) if (plan.All(s => Engines.Has(EngineKey(s.Engine)))) return plan;
        var need = plans[0].Select(s => EngineKey(s.Engine)).Distinct().Where(e => !Engines.Has(e)).Select(e => Engines.List.First(x => x.Key == e).Name);
        missing = string.Join(" и ", need);
        return null;
    }

    public static bool Possible(string src, string dst) => Plans(src, dst).Count > 0;

    static string LoFilter(string to, string family) => to switch
    {
        "docx" => "docx:MS Word 2007 XML", "doc" => "doc:MS Word 97", "odt" => "odt", "rtf" => "rtf:Rich Text Format",
        "txt" => "txt:Text (encoded):UTF8", "html" => family == "calc" ? "html:HTML (StarCalc)" : "html:XHTML Writer File:UTF8",
        "xlsx" => "xlsx:Calc MS Excel 2007 XML", "xls" => "xls:MS Excel 97", "ods" => "ods", "csv" => "csv:Text - txt - csv (StarCalc):44,34,76,1",
        "pptx" => "pptx:Impress MS PowerPoint 2007 XML", "ppt" => "ppt:MS PowerPoint 97", "odp" => "odp", "pdf" => "pdf", _ => to
    };

    /// <summary>Runs one step; returns produced files (in outDir).</summary>
    public static async Task<List<string>> RunStep(Step s, string input, string outDir, DocOptions o, CancellationToken ct, Action<System.Diagnostics.Process> started)
    {
        Directory.CreateDirectory(outDir);
        var name = Path.GetFileNameWithoutExtension(input);
        var target = Path.Combine(outDir, name + "." + s.To);
        Engines.Result r;
        switch (s.Engine)
        {
            case "soffice":
            case "soffice-pdf":
            {
                var profile = Path.Combine(Path.GetTempPath(), "CONVER", "lo-" + Guid.NewGuid().ToString("N"));
                var family = Calc.Contains(s.From) ? "calc" : Impress.Contains(s.From) ? "impress" : "writer";
                var args = new List<string> { "--headless", "--norestore", "--nolockcheck", "--nodefault", "--nologo", "-env:UserInstallation=" + new Uri(profile).AbsoluteUri };
                if (s.Engine == "soffice-pdf") args.Add("--infilter=writer_pdf_import");
                if (s.From == "csv") args.Add("--infilter=CSV:44,34,76,1");
                args.AddRange(new[] { "--convert-to", LoFilter(s.To, family), "--outdir", outDir, input });
                try { r = await Engines.Run(Engines.Soffice, args, ct, started: started); }
                finally { try { Directory.Delete(profile, true); } catch { } }
                if (!File.Exists(target)) throw new ConvertException("LibreOffice не смог сконвертировать файл. " + Tail(r.Err + r.Out));
                return new() { target };
            }
            case "pandoc":
            {
                var args = new List<string> { input, "-o", target };
                if (s.From is "txt") args.InsertRange(0, new[] { "-f", "markdown" });
                if (s.From is "md" or "markdown") args.InsertRange(0, new[] { "-f", "markdown" });
                if (s.To == "txt") args.AddRange(new[] { "-t", "plain" });
                if (s.To == "md") args.AddRange(new[] { "-t", "gfm" });
                if (s.To == "html") args.AddRange(new[] { "-s", "--embed-resources" });
                if (s.To is "epub" or "html" or "fb2" or "pptx" or "docx" or "odt") args.AddRange(new[] { "--metadata", "title=" + name });
                r = await Engines.Run(Engines.Pandoc, args, ct, started: started, workDir: Path.GetDirectoryName(input));
                if (r.Code != 0 || !File.Exists(target)) throw new ConvertException("Pandoc: " + Tail(r.Err));
                return new() { target };
            }
            case "calibre":
            {
                r = await Engines.Run(Engines.EbookConvert, new[] { input, target }, ct, started: started);
                if (r.Code != 0 || !File.Exists(target)) throw new ConvertException("Calibre: " + Tail(r.Err + r.Out));
                return new() { target };
            }
            case "poppler":
            {
                if (s.To is "png" or "jpg")
                {
                    var prefix = Path.Combine(outDir, name + "_стр");
                    r = await Engines.Run(Engines.PdfToPpm, new[] { "-r", Math.Clamp(o.ImageDpi, 36, 600).ToString(), s.To == "png" ? "-png" : "-jpeg", input, prefix }, ct, started: started);
                    var files = Directory.GetFiles(outDir, name + "_стр*." + s.To).OrderBy(x => x).ToList();
                    if (r.Code != 0 || files.Count == 0) throw new ConvertException("Poppler: " + Tail(r.Err));
                    return files;
                }
                if (s.To == "txt")
                {
                    r = await Engines.Run(Engines.PdfToText, new[] { "-layout", "-enc", "UTF-8", input, target }, ct, started: started);
                    if (r.Code != 0 || !File.Exists(target)) throw new ConvertException("Poppler: " + Tail(r.Err));
                    return new() { target };
                }
                if (s.To == "html")
                {
                    r = await Engines.Run(Engines.PdfToHtml, new[] { "-s", "-i", "-noframes", "-enc", "UTF-8", "-q", input, Path.Combine(outDir, name) }, ct, started: started);
                    var html = Directory.GetFiles(outDir, name + "*.html").FirstOrDefault();
                    if (html == null) throw new ConvertException("Poppler: " + Tail(r.Err));
                    if (html != target) File.Move(html, target, true);
                    return Directory.GetFiles(outDir).ToList();
                }
                throw new ConvertException("Poppler не умеет " + s.To);
            }
            case "magick":
            {
                var io = new ImageOptions { Format = "pdf", Quality = 92 };
                r = await Engines.Run(Engines.Magick, await ImageConverter.Args(io, input, target), ct, started: started);
                if (r.Code != 0 || !File.Exists(target)) throw new ConvertException("ImageMagick: " + Tail(r.Err));
                return new() { target };
            }
        }
        throw new ConvertException("Нет движка " + s.Engine);
    }

    public static string Tail(string s)
    {
        var lines = (s ?? "").Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0 && !x.StartsWith("Warning: failed to launch javaldx")).ToList();
        var t = string.Join(" ", lines.TakeLast(3));
        return t.Length > 400 ? t[^400..] : t;
    }
}
