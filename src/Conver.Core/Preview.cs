namespace Conver.Core;

/// <summary>Preview: a real 2-second sample encoded with the chosen settings, a frame of the original and of the result, and the measured size.</summary>
public static class Preview
{
    public record Result(string Original, string Converted, long EstimatedBytes, string Info);

    public static async Task<Result> Video(string input, VideoOptions o, CancellationToken ct = default)
    {
        var mi = await Probe.Media(input, ct) ?? throw new ConvertException("Файл не читается");
        var dir = Path.Combine(Converter.TempRoot, "preview-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        double t = o.TrimStart + Math.Max(0, ((o.TrimEnd > o.TrimStart ? o.TrimEnd : mi.Duration) - o.TrimStart) / 2 - 1);
        var orig = Path.Combine(dir, "orig.png"); var res = Path.Combine(dir, "res.png");
        var r = await Engines.Run(Engines.FFmpeg, new[] { "-hide_banner", "-y", "-ss", Fmt.N(t), "-i", input, "-frames:v", "1", "-vf", "scale='min(1280,iw)':-2", orig }, ct);
        if (r.Code != 0) throw new ConvertException(Converter.FfError(r.Err));
        var po = Json.Clone(o); po.TrimStart = t; po.TrimEnd = t + 2; po.SplitMinutes = 0;
        var fmt = po.Format;
        if (fmt is "gif" or "apng") { po.TrimEnd = t + 2; }
        var c = FfmpegConverter.Containers[fmt];
        var sample = Path.Combine(dir, "sample." + c.FileExt);
        var job = new Job { Category = Category.Video, Options = po, Inputs = { input } };
        var args = await FfmpegConverter.VideoArgs(job, po, input, mi, sample, dir, 2);
        r = await Engines.Run(Engines.FFmpeg, args, ct);
        if (r.Code != 0) throw new ConvertException(Converter.FfError(r.Err));
        r = await Engines.Run(Engines.FFmpeg, new[] { "-hide_banner", "-y", "-ss", "0.5", "-i", sample, "-frames:v", "1", "-vf", "scale='min(1280,iw)':-2", res }, ct);
        if (!File.Exists(res)) await Engines.Run(Engines.FFmpeg, new[] { "-hide_banner", "-y", "-i", sample, "-frames:v", "1", res }, ct);
        double dur = (o.TrimEnd > o.TrimStart ? o.TrimEnd : mi.Duration) - o.TrimStart;
        long est = o.Mode == QualityMode.TargetSize ? (long)(o.TargetSizeMb * 1048576) : (long)(new FileInfo(sample).Length / 2.0 * dur);
        var smi = await Probe.Media(sample, ct);
        var info = $"Результат: {smi?.Width}×{smi?.Height}" + (smi?.Fps > 0 ? $", {smi.Fps:0.##} fps" : "") + $", {smi?.VCodec?.ToUpperInvariant()}" + (smi?.HasAudio == true ? $" + {smi.ACodec?.ToUpperInvariant()}" : ", без звука")
                   + $"\nИсходник: {mi.Summary}, {Fmt.Size(mi.Size)}\nПримерный размер результата: {Fmt.Size(est)} (по пробному фрагменту 2 с)" + (job.Note != null ? "\n" + job.Note : "");
        return new Result(orig, File.Exists(res) ? res : null, est, info);
    }

    public static async Task<Result> Image(string input, ImageOptions o, CancellationToken ct = default)
    {
        var dir = Path.Combine(Converter.TempRoot, "preview-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        var orig = Path.Combine(dir, "orig.png");
        var r = await Engines.Run(Engines.Magick, new[] { input + "[0]", "-auto-orient", "-resize", "1600x1600>", "png:" + orig }, ct);
        if (r.Code != 0) throw new ConvertException("ImageMagick: " + DocConverter.Tail(r.Err));
        var fmt = o.Format == "svg" ? "png" : o.Format;
        var tmpO = Json.Clone(o); tmpO.Format = fmt;
        var conv = Path.Combine(dir, "res." + fmt);
        r = await Engines.Run(Engines.Magick, await ImageConverter.Args(tmpO, input, conv), ct);
        if (r.Code != 0 || !File.Exists(conv)) throw new ConvertException("ImageMagick: " + DocConverter.Tail(r.Err));
        var shown = Path.Combine(dir, "res.png");
        await Engines.Run(Engines.Magick, new[] { conv + "[0]", "-resize", "1600x1600>", "png:" + shown }, ct);
        var a = await Probe.Image(input, ct); var b = await Probe.Image(conv, ct);
        var info = $"Исходник: {a?.Width}×{a?.Height} {a?.Format}, {Fmt.Size(new FileInfo(input).Length)}\nРезультат: {b?.Width}×{b?.Height} {o.Format.ToUpperInvariant()}, {Fmt.Size(new FileInfo(conv).Length)}";
        return new Result(orig, File.Exists(shown) ? shown : null, new FileInfo(conv).Length, info);
    }
}
