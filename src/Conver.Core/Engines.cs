using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Conver.Core;

/// <summary>Locates the conversion engines. FFmpeg, ImageMagick, Pandoc and Poppler ship with CONVER (folder "engines");
/// LibreOffice and Calibre are big and are installed separately (button in Settings).</summary>
public static class Engines
{
    public static string Root = Environment.GetEnvironmentVariable("CONVER_ENGINES") ?? Path.Combine(AppContext.BaseDirectory, "engines");
    static bool Win => OperatingSystem.IsWindows();
    static string X(string n) => Win ? n + ".exe" : n;

    static string Find(string[] local, string name)
    {
        foreach (var p in local) if (File.Exists(p)) return p;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            try { var p = Path.Combine(dir.Trim('"'), X(name)); if (File.Exists(p)) return p; } catch { }
        }
        return null;
    }
    static string PF(params string[] parts) => Path.Combine(new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) }.Concat(parts).ToArray());
    static string PF86(params string[] parts) => Path.Combine(new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) }.Concat(parts).ToArray());

    public static string FFmpeg => Find(new[] { Path.Combine(Root, "ffmpeg", "bin", X("ffmpeg")), Path.Combine(Root, "ffmpeg", X("ffmpeg")) }, "ffmpeg");
    public static string FFprobe => Find(new[] { Path.Combine(Root, "ffmpeg", "bin", X("ffprobe")), Path.Combine(Root, "ffmpeg", X("ffprobe")) }, "ffprobe");
    public static string Magick => Find(new[] { Path.Combine(Root, "imagemagick", X("magick")) }, "magick");
    public static string Pandoc => Find(new[] { Path.Combine(Root, "pandoc", X("pandoc")) }, "pandoc");
    public static string PdfToPpm => Find(new[] { Path.Combine(Root, "poppler", "Library", "bin", X("pdftoppm")), Path.Combine(Root, "poppler", "bin", X("pdftoppm")) }, "pdftoppm");
    public static string PdfToText => PdfToPpm is string p ? Path.Combine(Path.GetDirectoryName(p), X("pdftotext")) : Find(Array.Empty<string>(), "pdftotext");
    public static string PdfToHtml => PdfToPpm is string p ? Path.Combine(Path.GetDirectoryName(p), X("pdftohtml")) : Find(Array.Empty<string>(), "pdftohtml");
    public static string Soffice => Find(new[] {
        Path.Combine(Root, "libreoffice", "program", X("soffice")),
        Win ? PF("LibreOffice", "program", "soffice.exe") : "/usr/bin/soffice",
        Win ? PF86("LibreOffice", "program", "soffice.exe") : "/usr/lib/libreoffice/program/soffice" }, "soffice");
    public static string EbookConvert => Find(new[] {
        Win ? PF("Calibre2", "ebook-convert.exe") : "/usr/bin/ebook-convert",
        Win ? PF86("Calibre2", "ebook-convert.exe") : "/opt/calibre/ebook-convert",
        Path.Combine(Root, "calibre", X("ebook-convert")) }, "ebook-convert");

    public static bool Has(string engine) => engine switch
    {
        "ffmpeg" => FFmpeg != null && FFprobe != null, "magick" => Magick != null, "pandoc" => Pandoc != null,
        "poppler" => PdfToPpm != null, "soffice" => Soffice != null, "calibre" => EbookConvert != null, _ => false
    };

    public static readonly (string Key, string Name, string Purpose, string WingetId, string Url)[] List =
    {
        ("ffmpeg", "FFmpeg", "видео и аудио", null, "https://ffmpeg.org"),
        ("magick", "ImageMagick", "изображения", null, "https://imagemagick.org"),
        ("pandoc", "Pandoc", "Markdown, HTML, DOCX, EPUB", null, "https://pandoc.org"),
        ("poppler", "Poppler", "PDF → изображения и текст", null, "https://poppler.freedesktop.org"),
        ("soffice", "LibreOffice", "Word, Excel, PowerPoint, PDF", "TheDocumentFoundation.LibreOffice", "https://www.libreoffice.org/download/download-libreoffice/"),
        ("calibre", "Calibre", "электронные книги EPUB, MOBI, AZW3, FB2", "calibre.calibre", "https://calibre-ebook.com/download_windows"),
    };

    // ---------------- process runner ----------------
    public sealed class Result { public int Code; public string Out = ""; public string Err = ""; public bool Canceled; }

    /// <summary>Runs a tool without blocking the UI. stdout/stderr lines are passed to callbacks. The started process is reported so the queue can suspend or kill it.</summary>
    public static async Task<Result> Run(string exe, IEnumerable<string> args, CancellationToken ct = default, Action<string> onOut = null, Action<string> onErr = null,
        Action<Process> started = null, string workDir = null, IDictionary<string, string> env = null, int threadsLimit = 0)
    {
        if (exe == null) throw new ConvertException("Движок не найден");
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = workDir ?? Path.GetTempPath() };
        foreach (var a in args) psi.ArgumentList.Add(a);
        if (env != null) foreach (var kv in env) psi.Environment[kv.Key] = kv.Value;
        var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var outSb = new StringBuilder(); var errSb = new StringBuilder();
        p.OutputDataReceived += (_, e) => { if (e.Data == null) return; lock (outSb) { if (outSb.Length < 2_000_000) outSb.AppendLine(e.Data); } onOut?.Invoke(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data == null) return; lock (errSb) { if (errSb.Length > 200_000) errSb.Remove(0, 100_000); errSb.AppendLine(e.Data); } onErr?.Invoke(e.Data); };
        p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
        try { if (Win) p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
        started?.Invoke(p);
        var r = new Result();
        using (ct.Register(() => { try { if (!p.HasExited) p.Kill(true); } catch { } r.Canceled = true; }))
            await p.WaitForExitAsync().ConfigureAwait(false);
        p.WaitForExit();
        r.Code = p.ExitCode; r.Out = outSb.ToString(); r.Err = errSb.ToString();
        return r;
    }

    // ---------------- suspend / resume (pause the queue) ----------------
    [DllImport("ntdll.dll")] static extern int NtSuspendProcess(IntPtr h);
    [DllImport("ntdll.dll")] static extern int NtResumeProcess(IntPtr h);
    [DllImport("libc", SetLastError = true)] static extern int kill(int pid, int sig);
    public static void Suspend(Process p) { try { if (p.HasExited) return; if (Win) NtSuspendProcess(p.Handle); else kill(p.Id, 19); } catch { } }
    public static void Resume(Process p) { try { if (p.HasExited) return; if (Win) NtResumeProcess(p.Handle); else kill(p.Id, 18); } catch { } }

    // ---------------- versions / GPU ----------------
    public static async Task<string> Version(string key)
    {
        try
        {
            (string exe, string arg) = key switch
            {
                "ffmpeg" => (FFmpeg, "-version"), "magick" => (Magick, "-version"), "pandoc" => (Pandoc, "--version"),
                "poppler" => (PdfToPpm, "-v"), "soffice" => (Soffice, "--version"), "calibre" => (EbookConvert, "--version"), _ => (null, null)
            };
            if (exe == null) return null;
            if (key == "soffice")
            {
                var ini = Path.Combine(Path.GetDirectoryName(exe), "version.ini");
                if (File.Exists(ini)) { var m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(ini), @"(?m)^(?:MsiProductVersion|ProductVersion)=([\d\.]+)"); if (m.Success) return "LibreOffice " + m.Groups[1].Value; }
            }
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(key == "soffice" ? 40 : 15));
            var r = await Run(exe, new[] { arg }, cts.Token);
            var line = (r.Out + "\n" + r.Err).Split('\n').Select(x => x.Trim()).FirstOrDefault(x => x.Length > 0) ?? "";
            if (line.Length == 0) return "установлен";
            return line.Length > 90 ? line[..90] : line;
        }
        catch { return null; }
    }

    public record GpuEncoder(string Vendor, string Codec, string Encoder);
    static List<GpuEncoder> _gpu;
    public static List<GpuEncoder> CachedGpu => _gpu;
    /// <summary>Real check: tries to encode a few frames with each hardware encoder; keeps only those that work on this PC.</summary>
    public static async Task<List<GpuEncoder>> DetectGpu(bool force = false)
    {
        if (_gpu != null && !force) return _gpu;
        var list = new List<GpuEncoder>();
        if (FFmpeg == null) return _gpu = list;
        var candidates = new (string v, string c, string e)[] {
            ("NVIDIA", "h264", "h264_nvenc"), ("NVIDIA", "hevc", "hevc_nvenc"), ("NVIDIA", "av1", "av1_nvenc"),
            ("Intel", "h264", "h264_qsv"), ("Intel", "hevc", "hevc_qsv"), ("Intel", "av1", "av1_qsv"),
            ("AMD", "h264", "h264_amf"), ("AMD", "hevc", "hevc_amf"), ("AMD", "av1", "av1_amf") };
        var enc = (await Run(FFmpeg, new[] { "-hide_banner", "-encoders" })).Out;
        foreach (var (v, c, e) in candidates)
        {
            if (!enc.Contains(" " + e + " ")) continue;
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var r = await Run(FFmpeg, new[] { "-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "color=black:s=640x360:r=25", "-frames:v", "5", "-c:v", e, "-f", "null", "-" }, cts.Token);
            if (r.Code == 0) list.Add(new GpuEncoder(v, c, e));
        }
        return _gpu = list;
    }
}

public class ConvertException : Exception { public ConvertException(string m) : base(m) { } }
