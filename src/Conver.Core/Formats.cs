namespace Conver.Core;

public enum Category { Video, Audio, Image, Document }

/// <summary>A file format: what we can read and write and with which engine. Only what the bundled/installed engines really do.</summary>
public record FormatInfo(string Ext, string Name, Category Cat, bool Read, bool Write, string Engine, string Note = null)
{
    public string Label => Note == null ? Name : $"{Name} — {Note}";
}

public static class Formats
{
    public static readonly List<FormatInfo> All = new()
    {
        // ---------- video (FFmpeg) ----------
        new("mp4", "MP4", Category.Video, true, true, "ffmpeg"), new("mkv", "MKV", Category.Video, true, true, "ffmpeg"),
        new("avi", "AVI", Category.Video, true, true, "ffmpeg"), new("mov", "MOV", Category.Video, true, true, "ffmpeg"),
        new("wmv", "WMV", Category.Video, true, true, "ffmpeg"), new("flv", "FLV", Category.Video, true, true, "ffmpeg"),
        new("webm", "WebM", Category.Video, true, true, "ffmpeg"), new("mpeg", "MPEG", Category.Video, true, true, "ffmpeg"),
        new("mpg", "MPG", Category.Video, true, true, "ffmpeg"), new("m4v", "M4V", Category.Video, true, true, "ffmpeg"),
        new("3gp", "3GP", Category.Video, true, true, "ffmpeg"), new("ts", "TS", Category.Video, true, true, "ffmpeg"),
        new("mts", "MTS", Category.Video, true, true, "ffmpeg"), new("m2ts", "M2TS", Category.Video, true, true, "ffmpeg"),
        new("vob", "VOB", Category.Video, true, true, "ffmpeg"), new("ogv", "OGV", Category.Video, true, true, "ffmpeg"),
        new("asf", "ASF", Category.Video, true, true, "ffmpeg"), new("divx", "DivX", Category.Video, true, true, "ffmpeg", "AVI с MPEG-4 (DIVX)"),
        new("xvid", "Xvid", Category.Video, true, true, "ffmpeg", "AVI с MPEG-4 (XVID)"), new("gif", "GIF", Category.Video, true, true, "ffmpeg", "анимация"),
        new("apng", "APNG", Category.Video, true, true, "ffmpeg", "анимированный PNG"), new("mxf", "MXF", Category.Video, true, true, "ffmpeg"),
        new("rmvb", "RMVB", Category.Video, true, false, "ffmpeg", "только чтение"), new("f4v", "F4V", Category.Video, true, false, "ffmpeg", "только чтение"),
        // ---------- audio (FFmpeg) ----------
        new("mp3", "MP3", Category.Audio, true, true, "ffmpeg"), new("wav", "WAV", Category.Audio, true, true, "ffmpeg"),
        new("flac", "FLAC", Category.Audio, true, true, "ffmpeg", "без потерь"), new("aac", "AAC", Category.Audio, true, true, "ffmpeg"),
        new("m4a", "M4A", Category.Audio, true, true, "ffmpeg"), new("wma", "WMA", Category.Audio, true, true, "ffmpeg"),
        new("ogg", "OGG Vorbis", Category.Audio, true, true, "ffmpeg"), new("opus", "OPUS", Category.Audio, true, true, "ffmpeg"),
        new("aiff", "AIFF", Category.Audio, true, true, "ffmpeg", "без потерь"), new("alac", "ALAC", Category.Audio, true, true, "ffmpeg", "без потерь, файл .m4a"),
        new("amr", "AMR", Category.Audio, true, true, "ffmpeg", "8 кГц моно"), new("ac3", "AC3", Category.Audio, true, true, "ffmpeg"),
        new("dts", "DTS", Category.Audio, true, true, "ffmpeg"), new("wv", "WavPack", Category.Audio, true, true, "ffmpeg", "без потерь"),
        new("tta", "TTA", Category.Audio, true, true, "ffmpeg", "без потерь"), new("caf", "CAF", Category.Audio, true, true, "ffmpeg"),
        new("ape", "APE", Category.Audio, true, false, "ffmpeg", "только чтение: кодировщика APE нет"),
        new("mid", "MIDI", Category.Audio, false, false, "none", "не поддерживается: MIDI — ноты, а не звук"),
        // ---------- images (ImageMagick) ----------
        new("jpg", "JPG", Category.Image, true, true, "magick"), new("jpeg", "JPEG", Category.Image, true, true, "magick"),
        new("png", "PNG", Category.Image, true, true, "magick"), new("webp", "WEBP", Category.Image, true, true, "magick"),
        new("bmp", "BMP", Category.Image, true, true, "magick"), new("gif", "GIF", Category.Image, true, true, "magick"),
        new("tiff", "TIFF", Category.Image, true, true, "magick"), new("tif", "TIF", Category.Image, true, true, "magick"),
        new("ico", "ICO", Category.Image, true, true, "magick", "значок до 256×256"), new("svg", "SVG", Category.Image, true, true, "magick", "запись: растр внутри SVG"),
        new("heic", "HEIC", Category.Image, true, false, "magick", "только чтение: кодировщика HEVC нет"), new("heif", "HEIF", Category.Image, true, false, "magick", "только чтение"),
        new("avif", "AVIF", Category.Image, true, true, "magick"), new("psd", "PSD", Category.Image, true, true, "magick", "чтение: сведённое изображение"),
        new("tga", "TGA", Category.Image, true, true, "magick"), new("dds", "DDS", Category.Image, true, true, "magick"),
        new("jp2", "JP2 (JPEG 2000)", Category.Image, true, true, "magick"), new("pdf", "PDF", Category.Image, false, true, "magick", "собрать PDF из изображений"),
        new("raw", "RAW (CR2, NEF, ARW, DNG, ORF, RW2…)", Category.Image, true, false, "magick", "только чтение"),
        // ---------- documents ----------
        new("pdf", "PDF", Category.Document, true, true, "soffice|poppler"), new("docx", "DOCX", Category.Document, true, true, "soffice|pandoc"),
        new("doc", "DOC", Category.Document, true, true, "soffice"), new("odt", "ODT", Category.Document, true, true, "soffice|pandoc"),
        new("rtf", "RTF", Category.Document, true, true, "soffice|pandoc"), new("txt", "TXT", Category.Document, true, true, "soffice|pandoc|poppler"),
        new("html", "HTML", Category.Document, true, true, "soffice|pandoc|poppler"), new("md", "Markdown (MD)", Category.Document, true, true, "pandoc"),
        new("xlsx", "XLSX", Category.Document, true, true, "soffice"), new("xls", "XLS", Category.Document, true, true, "soffice"),
        new("ods", "ODS", Category.Document, true, true, "soffice"), new("csv", "CSV", Category.Document, true, true, "soffice"),
        new("pptx", "PPTX", Category.Document, true, true, "soffice|pandoc"), new("ppt", "PPT", Category.Document, true, true, "soffice"),
        new("odp", "ODP", Category.Document, true, true, "soffice"), new("epub", "EPUB", Category.Document, true, true, "calibre|pandoc"),
        new("mobi", "MOBI", Category.Document, true, true, "calibre"), new("azw3", "AZW3 (Kindle)", Category.Document, true, true, "calibre"),
        new("fb2", "FB2", Category.Document, true, true, "calibre|pandoc"), new("png", "PNG (страницы PDF)", Category.Document, false, true, "poppler"),
        new("jpg", "JPG (страницы PDF)", Category.Document, false, true, "poppler"),
    };

    public static readonly string[] RawExt = { "cr2", "cr3", "nef", "arw", "dng", "orf", "rw2", "raf", "srw", "pef", "nrw", "sr2", "kdc", "3fr", "erf", "mef", "mos", "x3f" };
    static readonly string[] ExtraVideoIn = { "mpe", "m2t", "3g2", "ogm", "qt", "dv", "mjpeg", "y4m", "nut", "wtv", "trp", "tp", "mod", "tod", "amv", "evo", "h264", "h265", "hevc", "rm" };
    static readonly string[] ExtraAudioIn = { "mka", "oga", "spx", "mp2", "mpc", "au", "voc", "w64", "eac3", "thd", "aif", "aifc", "m4b", "3ga", "weba" };
    static readonly string[] ExtraImageIn = { "jfif", "pbm", "pgm", "ppm", "pnm", "xcf", "exr", "hdr", "jxl", "pcx", "emf", "wmf", "eps" };
    static readonly string[] ExtraDocIn = { "htm", "xhtml", "docm", "dotx", "xlsm", "pptm", "pps", "ppsx", "odg", "rst", "tex", "org", "textile", "azw", "lit", "pdb", "cbz", "djvu", "tsv" };

    public static string Ext(string path) => Path.GetExtension(path).TrimStart('.').ToLowerInvariant();

    public static IEnumerable<FormatInfo> Outputs(Category c) => All.Where(f => f.Cat == c && f.Write);

    /// <summary>Automatic detection of a file's category from extension and, if unknown, from the first bytes.</summary>
    public static Category? Detect(string path)
    {
        var e = Ext(path);
        if (e == "gif") return Category.Image;   // GIF files are added as images; GIF video is an output of the video page
        if (e == "pdf") return Category.Document;
        if (RawExt.Contains(e) || ExtraImageIn.Contains(e)) return Category.Image;
        if (ExtraVideoIn.Contains(e)) return Category.Video;
        if (ExtraAudioIn.Contains(e)) return Category.Audio;
        if (ExtraDocIn.Contains(e)) return Category.Document;
        var f = All.FirstOrDefault(x => x.Ext == e && x.Read);
        if (f != null) return f.Cat;
        return Sniff(path);
    }

    static Category? Sniff(string path)
    {
        try
        {
            var b = new byte[16]; using var fs = File.OpenRead(path); var n = fs.Read(b, 0, 16); if (n < 8) return null;
            string s(int o, int l) => System.Text.Encoding.ASCII.GetString(b, o, l);
            if (s(0, 4) == "%PDF") return Category.Document;
            if (b[0] == 0xFF && b[1] == 0xD8) return Category.Image;
            if (s(1, 3) == "PNG" || s(0, 4) == "GIF8" || s(0, 2) == "BM" || s(0, 4) == "8BPS") return Category.Image;
            if (s(4, 4) == "ftyp") { var brand = s(8, 4); return brand is "heic" or "heix" or "mif1" or "avif" ? Category.Image : brand.StartsWith("M4A") ? Category.Audio : Category.Video; }
            if (s(0, 4) == "RIFF") return s(8, 4) == "WAVE" ? Category.Audio : s(8, 4) == "WEBP" ? Category.Image : Category.Video;
            if (b[0] == 0x1A && b[1] == 0x45 && b[2] == 0xDF && b[3] == 0xA3) return Category.Video; // Matroska/WebM
            if (s(0, 3) == "ID3" || s(0, 4) == "fLaC" || s(0, 4) == "OggS") return Category.Audio;
            if (s(0, 2) == "PK") return Category.Document;
        }
        catch { }
        return null;
    }

    public static string CategoryName(Category c) => c switch { Category.Video => "Видео", Category.Audio => "Аудио", Category.Image => "Изображения", _ => "Документы" };
}
