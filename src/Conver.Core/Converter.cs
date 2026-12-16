using System.Globalization;

namespace Conver.Core;

/// <summary>Executes a job: temp folder → engine → integrity check → move to the destination (originals are never touched).</summary>
public static class Converter
{
    public static string TempRoot => Path.Combine(Path.GetTempPath(), "CONVER");

    public static async Task Run(Job job, CancellationToken ct)
    {
        var work = Path.Combine(TempRoot, job.Id.ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            foreach (var i in job.Inputs) if (!File.Exists(i)) throw new ConvertException("Файл не найден: " + i);
            Directory.CreateDirectory(job.OutputDir);
            var produced = job.Kind switch
            {
                JobKind.MergeVideo => await MergeVideo(job, work, ct),
                JobKind.MergeAudio => await MergeAudio(job, work, ct),
                JobKind.ImagesToGif or JobKind.ImagesToPdf => await ImageSequence(job, work, ct),
                _ => job.Category switch
                {
                    Category.Video => await Video(job, work, ct),
                    Category.Audio => await Audio(job, work, ct),
                    Category.Image => await Image(job, work, ct),
                    _ => await Document(job, work, ct)
                }
            };
            if (produced.Count == 0) throw new ConvertException("Движок не создал файл");
            foreach (var f in produced) await Verify(f, job, ct);
            job.Outputs.Clear();
            var baseName = Path.GetFileNameWithoutExtension(job.Inputs[0]);
            int n = 0;
            foreach (var f in produced)
            {
                n++;
                var dest = Destination(job, f, baseName, produced.Count > 1 ? n : 0);
                File.Move(f, dest);
                job.Outputs.Add(dest);
            }
        }
        finally { try { Directory.Delete(work, true); } catch { } }
    }

    // ---------------- naming ----------------
    public static string ApplyPattern(string pattern, string name, string fmt, int n)
    {
        var p = string.IsNullOrWhiteSpace(pattern) ? "{name}" : pattern;
        p = p.Replace("{name}", name).Replace("{fmt}", fmt.ToUpperInvariant()).Replace("{date}", DateTime.Now.ToString("yyyy-MM-dd")).Replace("{time}", DateTime.Now.ToString("HH-mm-ss"));
        p = p.Replace("{n}", n > 0 ? n.ToString("00") : "");
        foreach (var c in Path.GetInvalidFileNameChars()) p = p.Replace(c, '_');
        return p.Trim().Length == 0 ? name : p.Trim();
    }

    static string Destination(Job job, string produced, string baseName, int n)
    {
        var ext = Path.GetExtension(produced);
        var producedName = Path.GetFileNameWithoutExtension(produced);
        // keep engine-made suffixes (part numbers, page numbers)
        var suffix = producedName.StartsWith("out") ? producedName[3..] : "";
        var name = ApplyPattern(job.NamePattern, baseName, job.TargetFormat, 0) + suffix;
        if (n > 0 && suffix.Length == 0 && job.Outputs.Count > 0) name += "_" + n.ToString("00");
        var dest = Path.Combine(job.OutputDir, name + ext);
        int k = 2;
        while (File.Exists(dest) || job.Inputs.Any(i => string.Equals(Path.GetFullPath(i), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase)))
            dest = Path.Combine(job.OutputDir, $"{name} ({k++}){ext}");
        return dest;
    }

    // ---------------- progress ----------------
    static Action<string> FfProgress(Job job, double total)
    {
        return line =>
        {
            if (line.StartsWith("out_time_us=") || line.StartsWith("out_time_ms="))
            {
                if (long.TryParse(line[(line.IndexOf('=') + 1)..], out var us) && total > 0) job.Progress = us / 1_000_000.0 / total;
            }
            else if (line.StartsWith("speed=")) { var sp = line[6..].Trim(); if (sp != "N/A") job.Speed = "скорость " + sp.Replace("x", "×"); }
        };
    }

    static async Task<Engines.Result> Ff(Job job, List<string> args, double total, CancellationToken ct)
    {
        job.Indeterminate = total <= 0;
        var r = await Engines.Run(Engines.FFmpeg, args, ct, onOut: FfProgress(job, total), started: p => job.Proc = p);
        if (r.Canceled || ct.IsCancellationRequested) throw new OperationCanceledException();
        if (r.Code != 0) throw new ConvertException(FfError(r.Err));
        return r;
    }

    public static string FfError(string err)
    {
        var e = err ?? "";
        if (e.Contains("Invalid data found when processing input")) return "Файл повреждён или это не медиафайл";
        if (e.Contains("No such file or directory")) return "Файл не найден";
        if (e.Contains("Permission denied")) return "Нет доступа к файлу или папке";
        if (e.Contains("No space left")) return "Нет места на диске";
        if (e.Contains("Unknown encoder") || e.Contains("Encoder not found")) return "Кодировщик не подключён в FFmpeg";
        if (e.Contains("does not contain any stream") || e.Contains("matches no streams")) return "В файле нет нужной дорожки (видео или звука)";
        if (e.Contains("Could not find tag for codec") || e.Contains("codec not currently supported in container")) return "Этот кодек нельзя сохранить в выбранный формат";
        if (e.Contains("Error while opening encoder") || e.Contains("Error initializing output stream")) return "Кодировщик не принял настройки (разрешение, частота кадров или звук). " + DocConverter.Tail(e);
        return DocConverter.Tail(e);
    }

    // ---------------- categories ----------------
    static async Task<List<string>> Video(Job job, string work, CancellationToken ct)
    {
        var o = (VideoOptions)job.Options; var input = job.Inputs[0];
        var mi = await Probe.Media(input, ct) ?? throw new ConvertException("FFmpeg не может прочитать файл — он повреждён или формат неизвестен");
        var c = FfmpegConverter.Containers[o.Format];
        var outFile = Path.Combine(work, "out." + c.FileExt);
        double dur = mi.Duration;
        if (o.TrimEnd > 0 && o.TrimEnd > o.TrimStart) dur = o.TrimEnd - o.TrimStart; else if (o.TrimStart > 0) dur -= o.TrimStart;
        var args = await FfmpegConverter.VideoArgs(job, o, input, mi, outFile, work, dur);
        await Ff(job, args, dur, ct);
        return Directory.GetFiles(work, "out*." + c.FileExt).OrderBy(x => x).ToList();
    }

    static async Task<List<string>> Audio(Job job, string work, CancellationToken ct)
    {
        var o = (AudioOptions)job.Options; var input = job.Inputs[0];
        var mi = await Probe.Media(input, ct) ?? throw new ConvertException("FFmpeg не может прочитать файл — он повреждён или формат неизвестен");
        var af = FfmpegConverter.AudioFormats.TryGetValue(o.Format, out var x) ? x : throw new ConvertException("Нельзя записать " + o.Format.ToUpperInvariant());
        var outFile = Path.Combine(work, "out." + af.Ext);
        double dur = mi.Duration;
        if (o.TrimEnd > 0 && o.TrimEnd > o.TrimStart) dur = o.TrimEnd - o.TrimStart; else if (o.TrimStart > 0) dur -= o.TrimStart;
        await Ff(job, FfmpegConverter.AudioArgs(job, o, input, mi, outFile), dur, ct);
        return new() { outFile };
    }

    static async Task<List<string>> MergeVideo(Job job, string work, CancellationToken ct)
    {
        var o = (VideoOptions)job.Options;
        var infos = new List<MediaInfo>();
        foreach (var i in job.Inputs) infos.Add(await Probe.Media(i, ct) ?? throw new ConvertException("Не читается: " + Path.GetFileName(i)));
        var c = FfmpegConverter.Containers[o.Format];
        var outFile = Path.Combine(work, "out." + c.FileExt);
        await Ff(job, await FfmpegConverter.MergeVideoArgs(job, o, job.Inputs, infos, outFile, work), infos.Sum(i => i.Duration), ct);
        return new() { outFile };
    }

    static async Task<List<string>> MergeAudio(Job job, string work, CancellationToken ct)
    {
        var o = (AudioOptions)job.Options;
        var infos = new List<MediaInfo>();
        foreach (var i in job.Inputs) infos.Add(await Probe.Media(i, ct) ?? throw new ConvertException("Не читается: " + Path.GetFileName(i)));
        var af = FfmpegConverter.AudioFormats[o.Format];
        var outFile = Path.Combine(work, "out." + af.Ext);
        await Ff(job, FfmpegConverter.MergeAudioArgs(job, o, job.Inputs, infos, outFile), infos.Sum(i => i.Duration), ct);
        return new() { outFile };
    }

    static async Task<List<string>> Image(Job job, string work, CancellationToken ct)
    {
        var o = (ImageOptions)job.Options; var input = job.Inputs[0];
        if (Engines.Magick == null) throw new ConvertException("ImageMagick не найден");
        job.Indeterminate = true;
        var fmt = o.Format.ToLowerInvariant();
        bool svg = fmt == "svg";
        var outFile = Path.Combine(work, "out." + (svg ? "png" : fmt));
        var tmpO = svg ? Json.Clone(o) : o; if (svg) tmpO.Format = "png";
        var r = await Engines.Run(Engines.Magick, await ImageConverter.Args(tmpO, input, outFile), ct, started: p => job.Proc = p);
        if (r.Canceled || ct.IsCancellationRequested) throw new OperationCanceledException();
        if (r.Code != 0 || !File.Exists(outFile)) throw new ConvertException(MagickError(r.Err, input));
        if (svg)
        {
            var info = await Probe.Image(outFile, ct);
            var svgFile = Path.Combine(work, "out.svg");
            ImageConverter.WrapSvg(outFile, svgFile, info?.Width ?? 0, info?.Height ?? 0);
            File.Delete(outFile); outFile = svgFile;
        }
        // GIF→GIF with many frames is one file; others too
        return Directory.GetFiles(work, "out*." + (svg ? "svg" : fmt)).OrderBy(x => x).ToList();
    }

    static string MagickError(string err, string input)
    {
        var e = err ?? "";
        if (e.Contains("no decode delegate") || e.Contains("NoDecodeDelegateForThisImageFormat")) return "ImageMagick не умеет читать " + Formats.Ext(input).ToUpperInvariant();
        if (e.Contains("no encode delegate") || e.Contains("NoEncodeDelegateForThisImageFormat")) return "ImageMagick не умеет записывать этот формат";
        if (e.Contains("width or height exceeds limit")) return "Изображение слишком большое для этого формата";
        if (e.Contains("insufficient image data") || e.Contains("corrupt")) return "Файл изображения повреждён";
        return "ImageMagick: " + DocConverter.Tail(e);
    }

    static async Task<List<string>> ImageSequence(Job job, string work, CancellationToken ct)
    {
        var o = (ImageOptions)job.Options; bool pdf = job.Kind == JobKind.ImagesToPdf;
        job.Indeterminate = true;
        var outFile = Path.Combine(work, "out." + (pdf ? "pdf" : "gif"));
        var r = await Engines.Run(Engines.Magick, await ImageConverter.SequenceArgs(o, job.Inputs, outFile, pdf), ct, started: p => job.Proc = p);
        if (r.Canceled || ct.IsCancellationRequested) throw new OperationCanceledException();
        if (r.Code != 0 || !File.Exists(outFile)) throw new ConvertException(MagickError(r.Err, job.Inputs[0]));
        return new() { outFile };
    }

    static async Task<List<string>> Document(Job job, string work, CancellationToken ct)
    {
        var o = (DocOptions)job.Options; var input = job.Inputs[0];
        var src = Formats.Ext(input); if (src == "htm") src = "html"; if (src == "markdown") src = "md"; if (src == "jpeg") src = "jpg"; if (src == "tif") src = "tiff";
        var dst = o.Format.ToLowerInvariant();
        var plan = DocConverter.Choose(src, dst, out var missing);
        if (plan == null)
            throw new ConvertException(missing != null ? $"Нужен {missing} — установите его в «Настройки → Движки»" : $"Конвертация {src.ToUpperInvariant()} → {dst.ToUpperInvariant()} не поддерживается");
        job.Indeterminate = plan.Count == 1;
        // copy input into the work folder with a simple name: engines dislike some paths, and the original stays untouched
        var copy = Path.Combine(work, "in", "out." + src);
        Directory.CreateDirectory(Path.GetDirectoryName(copy));
        File.Copy(input, copy);
        var cur = new List<string> { copy };
        for (int i = 0; i < plan.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var stepDir = Path.Combine(work, "s" + i);
            cur = await DocConverter.RunStep(plan[i], cur[0], stepDir, o, ct, p => job.Proc = p);
            job.Progress = (i + 1.0) / plan.Count;
        }
        var final = Path.Combine(work, "final"); Directory.CreateDirectory(final);
        var outs = new List<string>();
        foreach (var f in cur) { var d = Path.Combine(final, Path.GetFileName(f)); File.Move(f, d); outs.Add(d); }
        // extra files (HTML images) live next to the main file
        return outs.Where(f => Formats.Ext(f) == dst || dst is "png" or "jpg").ToList() is { Count: > 0 } main ? main.Concat(outs.Except(main)).ToList() : outs;
    }

    // ---------------- integrity check ----------------
    public static async Task Verify(string file, Job job, CancellationToken ct)
    {
        var fi = new FileInfo(file);
        if (!fi.Exists || fi.Length == 0) throw new ConvertException("Результат пустой");
        var ext = Formats.Ext(file);
        if (job.Category is Category.Video or Category.Audio || job.Kind is JobKind.MergeVideo or JobKind.MergeAudio)
        {
            var mi = await Probe.Media(file, ct) ?? throw new ConvertException("Проверка не пройдена: результат не читается");
            bool wantVideo = job.Category == Category.Video && job.Kind != JobKind.ExtractAudio;
            if (wantVideo && !mi.HasVideo) throw new ConvertException("Проверка не пройдена: в результате нет видео");
            if (!wantVideo && !mi.HasAudio) throw new ConvertException("Проверка не пройдена: в результате нет звука");
            if (ext is not ("gif" or "png") && mi.Duration <= 0 && !wantVideo) throw new ConvertException("Проверка не пройдена: нулевая длительность");
            return;
        }
        var head = new byte[128]; int got; using (var fs = File.OpenRead(file)) got = fs.Read(head, 0, 128);
        string s(int o, int l) => o + l <= got ? System.Text.Encoding.ASCII.GetString(head, o, l) : "";
        switch (ext)
        {
            case "pdf": if (s(0, 4) != "%PDF") throw new ConvertException("Проверка не пройдена: это не PDF"); return;
            case "docx": case "xlsx": case "pptx": case "odt": case "ods": case "odp": case "epub":
                if (s(0, 2) != "PK") throw new ConvertException("Проверка не пройдена: файл повреждён"); return;
            case "mobi": case "azw3": if (s(60, 8) != "BOOKMOBI") throw new ConvertException("Проверка не пройдена: это не MOBI/AZW3"); return;
            case "svg": if (!File.ReadAllText(file).Contains("<svg")) throw new ConvertException("Проверка не пройдена: это не SVG"); return;
        }
        if (job.Category == Category.Image || job.Kind is JobKind.ImagesToGif || ext is "png" or "jpg" && job.Category == Category.Document)
        {
            if (Engines.Magick != null && ext is not ("pdf" or "ico"))
            {
                var info = await Probe.Image(file, ct);
                if (info == null || info.Width <= 0) throw new ConvertException("Проверка не пройдена: изображение не читается");
            }
        }
    }
}
