using System.Globalization;

namespace Conver.Core;

/// <summary>Video and audio through FFmpeg: builds the exact command line from the options.</summary>
public static class FfmpegConverter
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static string N(double d) => d.ToString("0.###", Inv);

    // ---------------- containers ----------------
    public record Container(string Ext, string Muxer, string DefVideo, string DefAudio, string[] Video, string[] Audio, string FileExt);
    public static readonly Dictionary<string, Container> Containers = new()
    {
        ["mp4"] = new("mp4", "mp4", "h264", "aac", new[] { "h264", "hevc", "av1", "vp9", "mpeg4", "mpeg2" }, new[] { "aac", "mp3", "ac3", "opus", "flac", "alac" }, "mp4"),
        ["m4v"] = new("m4v", "mp4", "h264", "aac", new[] { "h264", "hevc", "mpeg4" }, new[] { "aac", "ac3", "alac" }, "m4v"),
        ["mov"] = new("mov", "mov", "h264", "aac", new[] { "h264", "hevc", "prores", "dnxhd", "mpeg4", "mpeg2", "av1" }, new[] { "aac", "pcm_s16le", "pcm_s24le", "alac", "mp3", "ac3" }, "mov"),
        ["mkv"] = new("mkv", "matroska", "h264", "aac", new[] { "h264", "hevc", "av1", "vp8", "vp9", "mpeg2", "mpeg4", "prores", "dnxhd", "theora", "wmv" }, new[] { "*" }, "mkv"),
        ["avi"] = new("avi", "avi", "mpeg4", "mp3", new[] { "mpeg4", "h264", "mpeg2" }, new[] { "mp3", "ac3", "pcm_s16le" }, "avi"),
        ["divx"] = new("divx", "avi", "mpeg4", "mp3", new[] { "mpeg4" }, new[] { "mp3", "ac3" }, "divx"),
        ["xvid"] = new("xvid", "avi", "mpeg4", "mp3", new[] { "mpeg4" }, new[] { "mp3", "ac3" }, "avi"),
        ["wmv"] = new("wmv", "asf", "wmv", "wmav2", new[] { "wmv" }, new[] { "wmav2" }, "wmv"),
        ["asf"] = new("asf", "asf", "wmv", "wmav2", new[] { "wmv", "mpeg4" }, new[] { "wmav2", "mp3" }, "asf"),
        ["flv"] = new("flv", "flv", "h264", "aac", new[] { "h264" }, new[] { "aac", "mp3" }, "flv"),
        ["webm"] = new("webm", "webm", "vp9", "opus", new[] { "vp9", "vp8", "av1" }, new[] { "opus", "vorbis" }, "webm"),
        ["mpeg"] = new("mpeg", "vob", "mpeg2", "mp2", new[] { "mpeg2" }, new[] { "mp2", "ac3" }, "mpeg"),
        ["mpg"] = new("mpg", "vob", "mpeg2", "mp2", new[] { "mpeg2" }, new[] { "mp2", "ac3" }, "mpg"),
        ["vob"] = new("vob", "vob", "mpeg2", "ac3", new[] { "mpeg2" }, new[] { "ac3", "mp2" }, "vob"),
        ["3gp"] = new("3gp", "3gp", "h264", "aac", new[] { "h264", "mpeg4" }, new[] { "aac", "amr_nb" }, "3gp"),
        ["ts"] = new("ts", "mpegts", "h264", "aac", new[] { "h264", "hevc", "mpeg2" }, new[] { "aac", "ac3", "mp2", "mp3" }, "ts"),
        ["mts"] = new("mts", "mpegts", "h264", "ac3", new[] { "h264", "hevc", "mpeg2" }, new[] { "ac3", "aac" }, "mts"),
        ["m2ts"] = new("m2ts", "mpegts", "h264", "ac3", new[] { "h264", "hevc", "mpeg2" }, new[] { "ac3", "aac" }, "m2ts"),
        ["ogv"] = new("ogv", "ogg", "theora", "vorbis", new[] { "theora" }, new[] { "vorbis", "opus" }, "ogv"),
        ["mxf"] = new("mxf", "mxf", "mpeg2", "pcm_s16le", new[] { "mpeg2", "dnxhd" }, new[] { "pcm_s16le" }, "mxf"),
        ["gif"] = new("gif", "gif", "gif", null, new[] { "gif" }, Array.Empty<string>(), "gif"),
        ["apng"] = new("apng", "apng", "apng", null, new[] { "apng" }, Array.Empty<string>(), "png"),
    };

    public static readonly (string Key, string Name)[] VideoCodecs = {
        ("auto", "Авто (лучший для формата)"), ("h264", "H.264 / AVC"), ("hevc", "H.265 / HEVC"), ("av1", "AV1"), ("vp8", "VP8"), ("vp9", "VP9"),
        ("mpeg2", "MPEG-2"), ("mpeg4", "MPEG-4 (DivX/Xvid)"), ("prores", "Apple ProRes"), ("dnxhd", "Avid DNxHD/DNxHR"), ("wmv", "WMV"), ("theora", "Theora"),
        ("copy", "Без перекодирования (быстро, без изменений)") };

    public static string[] CodecsFor(string format) => Containers.TryGetValue(format, out var c) ? c.Video : Array.Empty<string>();

    // ---------------- encoders ----------------
    static async Task<(string enc, string hwVendor)> Encoder(string codec, string hardware)
    {
        if (codec is "h264" or "hevc" or "av1" && hardware != "cpu")
        {
            var gpus = await Engines.DetectGpu();
            var g = gpus.FirstOrDefault(x => x.Codec == codec && (hardware == "auto" || x.Vendor == hardware));
            if (g != null) return (g.Encoder, g.Vendor);
        }
        return (codec switch
        {
            "h264" => "libx264", "hevc" => "libx265", "av1" => "libsvtav1", "vp8" => "libvpx", "vp9" => "libvpx-vp9",
            "mpeg2" => "mpeg2video", "mpeg4" => "mpeg4", "prores" => "prores_ks", "dnxhd" => "dnxhd", "wmv" => "wmv2",
            "theora" => "libtheora", "gif" => "gif", "apng" => "apng", _ => "libx264"
        }, null);
    }

    static int Crf264(int q) => (int)Math.Round(34 - q * 0.19);

    static void QualityArgs(List<string> a, string enc, VideoOptions o, double durationSec, int audioKbps)
    {
        int q = Math.Clamp(o.Quality, 0, 100);
        long vk = o.BitrateKbps;
        if (o.Mode == QualityMode.TargetSize && durationSec > 0)
            vk = Math.Max(80, (long)(o.TargetSizeMb * 8192 / durationSec * 0.97) - audioKbps);
        bool rate = o.Mode != QualityMode.Quality;
        if (enc is "prores_ks") { a.AddRange(new[] { "-profile:v", q >= 85 ? "3" : q >= 55 ? "2" : q >= 30 ? "1" : "0", "-vendor", "apl0" }); return; }
        if (enc is "dnxhd") { a.AddRange(new[] { "-profile:v", q >= 80 ? "dnxhr_hq" : q >= 45 ? "dnxhr_sq" : "dnxhr_lb" }); return; }
        if (enc is "gif" or "apng") return;
        if (rate)
        {
            a.AddRange(new[] { "-b:v", vk + "k", "-maxrate", (vk * 3 / 2) + "k", "-bufsize", (vk * 2) + "k" });
            if (enc.EndsWith("_nvenc")) a.AddRange(new[] { "-rc", "vbr" });
            return;
        }
        int crf = Crf264(q);
        switch (enc)
        {
            case "libx264": a.AddRange(new[] { "-crf", crf.ToString() }); break;
            case "libx265": a.AddRange(new[] { "-crf", (crf + 4).ToString() }); break;
            case "libsvtav1": a.AddRange(new[] { "-crf", ((int)Math.Round(50 - q * 0.3)).ToString() }); break;
            case "libvpx": case "libvpx-vp9": a.AddRange(new[] { "-crf", ((int)Math.Round(50 - q * 0.33)).ToString(), "-b:v", enc == "libvpx" ? "20M" : "0" }); break;
            case "libtheora": a.AddRange(new[] { "-q:v", Math.Clamp((int)Math.Round(q / 10.0), 0, 10).ToString() }); break;
            case "mpeg2video": case "mpeg4": case "wmv2": case "flv":
                a.AddRange(new[] { "-q:v", Math.Clamp((int)Math.Round(2 + (100 - q) * 0.12), 1, 31).ToString() }); break;
            default:
                if (enc.EndsWith("_nvenc")) a.AddRange(new[] { "-rc", "vbr", "-cq", (crf + (enc.StartsWith("hevc") ? 3 : 1)).ToString(), "-b:v", "0" });
                else if (enc.EndsWith("_qsv")) a.AddRange(new[] { "-global_quality", (crf + 2).ToString() });
                else if (enc.EndsWith("_amf")) a.AddRange(new[] { "-rc", "cqp", "-qp_i", crf.ToString(), "-qp_p", (crf + 2).ToString() });
                break;
        }
    }

    static void SpeedArgs(List<string> a, string enc, string speed)
    {
        int s = speed switch { "fastest" => 0, "fast" => 1, "slow" => 3, "slowest" => 4, _ => 2 };
        if (enc is "libx264" or "libx265") a.AddRange(new[] { "-preset", new[] { "veryfast", "faster", "medium", "slow", "veryslow" }[s] });
        else if (enc == "libsvtav1") a.AddRange(new[] { "-preset", new[] { "12", "10", "8", "6", "4" }[s] });
        else if (enc is "libvpx" or "libvpx-vp9") { a.AddRange(new[] { "-deadline", "good", "-cpu-used", new[] { "5", "4", "2", "1", "0" }[s] }); if (enc == "libvpx-vp9") a.AddRange(new[] { "-row-mt", "1" }); }
        else if (enc.EndsWith("_nvenc")) a.AddRange(new[] { "-preset", new[] { "p1", "p3", "p5", "p6", "p7" }[s] });
        else if (enc.EndsWith("_qsv")) a.AddRange(new[] { "-preset", new[] { "veryfast", "faster", "medium", "slow", "veryslow" }[s] });
        else if (enc.EndsWith("_amf")) a.AddRange(new[] { "-quality", new[] { "speed", "speed", "balanced", "quality", "quality" }[s] });
    }

    // ---------------- filters ----------------
    public static string FontFile()
    {
        foreach (var f in new[] { @"C:\Windows\Fonts\arialbd.ttf", @"C:\Windows\Fonts\arial.ttf", @"C:\Windows\Fonts\segoeui.ttf", "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf", "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf" })
            if (File.Exists(f)) return f;
        return null;
    }
    public static string FilterPath(string p) => "'" + p.Replace("\\", "/").Replace(":", "\\:").Replace("'", "\\'") + "'";

    static double Ratio(string aspect)
    {
        var p = aspect.Split(':'); return p.Length == 2 && double.TryParse(p[0], NumberStyles.Float, Inv, out var a) && double.TryParse(p[1], NumberStyles.Float, Inv, out var b) && b > 0 ? a / b : 0;
    }

    /// <summary>Video filter chain (without watermark image): rotate, flip, aspect, scale, fps, text watermark.</summary>
    public static List<string> VideoFilters(VideoOptions o, MediaInfo mi, string workDir, bool forGif = false)
    {
        var f = new List<string>();
        switch (o.Rotate) { case 90: f.Add("transpose=1"); break; case 180: f.Add("hflip,vflip"); break; case 270: f.Add("transpose=2"); break; }
        if (o.FlipH) f.Add("hflip");
        if (o.FlipV) f.Add("vflip");
        var r = Ratio(o.Aspect);
        if (r > 0)
        {
            var R = N(r);
            f.Add(o.AspectFit switch
            {
                AspectMode.Crop => $"crop=trunc(min(iw\\,ih*{R})/2)*2:trunc(min(ih\\,iw/{R})/2)*2",
                AspectMode.Stretch => $"scale=trunc(ih*{R}/2)*2:ih",
                _ => $"pad=trunc(max(iw\\,ih*{R})/2)*2:trunc(max(ih\\,iw/{R})/2)*2:(ow-iw)/2:(oh-ih)/2:black"
            });
            f.Add("setsar=1");
        }
        int w = o.Width, h = o.Height;
        if (forGif && w == 0 && h == 0) w = Math.Min(480, mi?.Width ?? 480);
        if (w > 0 && h > 0) { f.Add($"scale={w}:{h}:force_original_aspect_ratio=decrease:flags=lanczos"); f.Add($"pad={w}:{h}:(ow-iw)/2:(oh-ih)/2:black"); f.Add("setsar=1"); }
        else if (h > 0) f.Add($"scale=-2:{h}:flags=lanczos");
        else if (w > 0) f.Add($"scale={w}:-2:flags=lanczos");
        double fps = o.Fps; if (forGif && fps <= 0) fps = Math.Min(15, mi?.Fps > 0 ? mi.Fps : 15);
        if (fps > 0) f.Add("fps=" + N(fps));
        if (!string.IsNullOrWhiteSpace(o.WatermarkText) && FontFile() is string font)
        {
            var tf = Path.Combine(workDir, "watermark.txt"); File.WriteAllText(tf, o.WatermarkText);
            var size = Math.Clamp(o.WatermarkSize, 1, 30);
            var (x, y) = Pos(o.WatermarkPos, "tw", "th");
            f.Add($"drawtext=fontfile={FilterPath(font)}:textfile={FilterPath(tf)}:fontsize=h*{size}/100:fontcolor=white@{N(o.WatermarkOpacity / 100.0)}:shadowcolor=black@0.5:shadowx=2:shadowy=2:x={x}:y={y}");
        }
        return f;
    }
    static (string x, string y) Pos(string pos, string ww, string hh) => pos switch
    {
        "tl" => ("w*0.03", "h*0.03"), "tr" => ($"w-{ww}-w*0.03", "h*0.03"), "bl" => ("w*0.03", $"h-{hh}-h*0.03"),
        "c" => ($"(w-{ww})/2", $"(h-{hh})/2"), _ => ($"w-{ww}-w*0.03", $"h-{hh}-h*0.03")
    };

    // ---------------- audio codec helpers ----------------
    public static (string enc, List<string> extra) AudioEncoder(string codec, int kbps, int bitDepth, MediaInfo mi)
    {
        var x = new List<string>();
        bool hi = bitDepth >= 24 || (bitDepth == 0 && mi?.BitsPerSample > 16);
        switch (codec)
        {
            case "mp3": x.AddRange(new[] { "-b:a", Math.Clamp(kbps, 32, 320) + "k" }); return ("libmp3lame", x);
            case "aac": x.AddRange(new[] { "-b:a", Math.Clamp(kbps, 32, 512) + "k" }); return ("aac", x);
            case "opus": x.AddRange(new[] { "-b:a", Math.Clamp(kbps, 16, 510) + "k" }); return ("libopus", x);
            case "vorbis": x.AddRange(new[] { "-b:a", Math.Clamp(kbps, 48, 500) + "k" }); return ("libvorbis", x);
            case "ac3": x.AddRange(new[] { "-b:a", Math.Clamp(kbps, 96, 640) + "k" }); return ("ac3", x);
            case "mp2": x.AddRange(new[] { "-b:a", Math.Clamp(kbps, 64, 384) + "k" }); return ("mp2", x);
            case "wmav2": x.AddRange(new[] { "-b:a", Math.Clamp(kbps, 32, 320) + "k" }); return ("wmav2", x);
            case "amr_nb": x.AddRange(new[] { "-ar", "8000", "-ac", "1", "-b:a", "12.2k" }); return ("libopencore_amrnb", x);
            case "flac": if (hi) x.AddRange(new[] { "-sample_fmt", "s32" }); return ("flac", x);
            case "alac": if (hi) x.AddRange(new[] { "-sample_fmt", "s32p" }); return ("alac", x);
            case "pcm_s24le": return ("pcm_s24le", x);
            case "pcm_s16le": return (hi ? "pcm_s24le" : "pcm_s16le", x);
            case "pcm_s16be": return (hi ? "pcm_s24be" : "pcm_s16be", x);
            case "dts": x.AddRange(new[] { "-strict", "-2", "-b:a", Math.Clamp(kbps * 4, 320, 1509) + "k" }); return ("dca", x);
            case "wavpack": return ("wavpack", x);
            case "tta": return ("tta", x);
            default: x.AddRange(new[] { "-b:a", kbps + "k" }); return ("aac", x);
        }
    }

    static readonly Dictionary<string, string> SourceToKey = new() {
        ["aac"] = "aac", ["mp3"] = "mp3", ["ac3"] = "ac3", ["opus"] = "opus", ["vorbis"] = "vorbis", ["flac"] = "flac", ["alac"] = "alac",
        ["mp2"] = "mp2", ["wmav2"] = "wmav2", ["pcm_s16le"] = "pcm_s16le", ["pcm_s24le"] = "pcm_s24le", ["amr_nb"] = "amr_nb" };

    // ---------------- video ----------------
    public static async Task<List<string>> VideoArgs(Job job, VideoOptions o, string input, MediaInfo mi, string output, string workDir, double dur)
    {
        var a = new List<string> { "-hide_banner", "-y", "-progress", "pipe:1", "-nostats" };
        if (o.TrimStart > 0) a.AddRange(new[] { "-ss", N(o.TrimStart) });
        a.AddRange(new[] { "-i", input });
        if (o.TrimEnd > 0 && o.TrimEnd > o.TrimStart) a.AddRange(new[] { "-t", N(o.TrimEnd - o.TrimStart) });
        bool wmImg = !string.IsNullOrWhiteSpace(o.WatermarkImage) && File.Exists(o.WatermarkImage);
        if (wmImg) a.AddRange(new[] { "-i", o.WatermarkImage });

        var fmt = o.Format.ToLowerInvariant();
        if (!Containers.TryGetValue(fmt, out var c)) throw new ConvertException("Неизвестный формат " + fmt);
        if (fmt is "gif" or "apng") return GifArgs(a, o, mi, output, workDir, fmt);
        if (mi != null && !mi.HasVideo) throw new ConvertException("В файле нет видеодорожки — используйте раздел «Аудио»");

        // video codec
        var codec = o.Codec;
        if (codec == "copy")
        {
            a.AddRange(new[] { "-map", "0:v:0", "-c:v", "copy" });
        }
        else
        {
            if (codec == "auto" || !c.Video.Contains(codec)) { if (codec != "auto") job.Note = $"{codec.ToUpperInvariant()} нельзя в {fmt.ToUpperInvariant()} — использую {c.DefVideo.ToUpperInvariant()}"; codec = c.DefVideo; }
            var (enc, vendor) = await Encoder(codec, o.Hardware);
            if (vendor != null) job.Note = (job.Note == null ? "" : job.Note + " · ") + "GPU " + vendor;
            var vf = VideoFilters(o, mi, workDir);
            if (wmImg)
            {
                int outW = o.Width > 0 ? o.Width : (o.Rotate is 90 or 270 ? mi?.Height : mi?.Width) ?? 1280;
                int wmW = Math.Max(16, outW * Math.Clamp(o.WatermarkSize, 1, 40) * 3 / 100);
                var (x, y) = Pos(o.WatermarkPos, "overlay_w", "overlay_h");
                x = x.Replace("w*", "main_w*").Replace("w-", "main_w-").Replace("(w", "(main_w"); y = y.Replace("h*", "main_h*").Replace("h-", "main_h-").Replace("(h", "(main_h");
                var chain = vf.Count > 0 ? string.Join(",", vf) : "null";
                a.AddRange(new[] { "-filter_complex", $"[0:v]{chain}[base];[1:v]scale={wmW}:-1,format=rgba,colorchannelmixer=aa={N(o.WatermarkOpacity / 100.0)}[wm];[base][wm]overlay={x}:{y}[vout]", "-map", "[vout]" });
            }
            else
            {
                a.AddRange(new[] { "-map", "0:v:0" });
                if (vf.Count > 0) a.AddRange(new[] { "-vf", string.Join(",", vf) });
            }
            a.AddRange(new[] { "-c:v", enc });
            int aK = o.Audio == "remove" ? 0 : o.AudioBitrate;
            QualityArgs(a, enc, o, dur, aK);
            SpeedArgs(a, enc, o.Speed);
            if (enc == "prores_ks") a.AddRange(new[] { "-pix_fmt", "yuv422p10le" });
            else if (enc == "dnxhd") a.AddRange(new[] { "-pix_fmt", "yuv422p" });
            else if (enc.EndsWith("_qsv")) a.AddRange(new[] { "-pix_fmt", "nv12" });
            else a.AddRange(new[] { "-pix_fmt", "yuv420p" });
            if (enc == "mpeg4" && fmt == "divx") a.AddRange(new[] { "-vtag", "DIVX" });
            if (enc == "mpeg4" && fmt is "xvid" or "avi") a.AddRange(new[] { "-vtag", "XVID" });
            if (enc == "libx265" && fmt is "mp4" or "mov" or "m4v") a.AddRange(new[] { "-tag:v", "hvc1" });
            if (codec == "h264" && fmt == "3gp") a.AddRange(new[] { "-profile:v", "baseline", "-level", "3.1" });
            if (enc == "mpeg2video" && fmt is "mpeg" or "mpg" or "vob" or "mxf") { a.AddRange(new[] { "-g", "15", "-bf", "2" }); if (o.Mode == QualityMode.Quality && fmt == "mxf") a.AddRange(new[] { "-b:v", "25M", "-maxrate", "25M", "-minrate", "25M", "-bufsize", "4M" }); }
            if (o.Threads > 0) a.AddRange(new[] { "-threads", o.Threads.ToString() });
        }

        // audio
        AudioForVideo(a, o, c, mi);

        a.AddRange(new[] { "-map_metadata", "0", "-sn" });
        if (fmt is "mp4" or "mov" or "m4v") a.AddRange(new[] { "-movflags", "+faststart" });
        if (fmt == "m2ts") a.AddRange(new[] { "-mpegts_m2ts_mode", "1" });

        if (o.SplitMinutes > 0)
        {
            var seg = Math.Max(1, o.SplitMinutes * 60);
            if (o.Codec != "copy") a.AddRange(new[] { "-force_key_frames", $"expr:gte(t,n_forced*{N(seg)})" });
            a.AddRange(new[] { "-f", "segment", "-segment_time", N(seg), "-reset_timestamps", "1", "-segment_format", c.Muxer,
                Path.Combine(Path.GetDirectoryName(output), Path.GetFileNameWithoutExtension(output) + "_часть%02d." + c.FileExt) });
            return a;
        }
        a.AddRange(new[] { "-f", c.Muxer, output });
        return a;
    }

    static void AudioForVideo(List<string> a, VideoOptions o, Container c, MediaInfo mi)
    {
        if (o.Audio == "remove" || mi != null && !mi.HasAudio || c.DefAudio == null) { a.Add("-an"); return; }
        a.AddRange(new[] { "-map", "0:a:0?" });
        bool compat(string k) => c.Audio.Contains("*") || c.Audio.Contains(k);
        var srcKey = mi?.ACodec != null && SourceToKey.TryGetValue(mi.ACodec, out var sk) ? sk : null;
        var want = o.Audio;
        if (want == "copy" && srcKey != null && compat(srcKey)) { a.AddRange(new[] { "-c:a", "copy" }); return; }
        if (want == "auto" && o.CopyIfPossible && !o.Normalize && srcKey != null && compat(srcKey) && srcKey is "aac" or "opus" or "ac3" or "mp3" or "vorbis")
        { a.AddRange(new[] { "-c:a", "copy" }); return; }
        if (want is "auto" or "copy" || !compat(want)) want = c.DefAudio;
        var (enc, extra) = AudioEncoder(want, o.AudioBitrate, 0, mi);
        a.AddRange(new[] { "-c:a", enc }); a.AddRange(extra);
        if (o.Normalize) a.AddRange(new[] { "-af", "loudnorm=I=-16:TP=-1.5:LRA=11" });
        var ar = enc switch { "libopus" => 48000, "ac3" or "mp2" or "dca" => 48000, "libopencore_amrnb" => 8000, _ => 0 };
        if (c.Ext == "mxf") ar = 48000;
        if (o.Normalize && ar == 0) ar = mi?.SampleRate is int sr && sr > 0 && sr <= 96000 ? sr : 48000;
        if (ar > 0 && !extra.Contains("-ar")) a.AddRange(new[] { "-ar", ar.ToString() });
        if (enc is "libmp3lame" or "mp2" or "wmav2" && mi?.Channels > 2) a.AddRange(new[] { "-ac", "2" });
    }

    static List<string> GifArgs(List<string> a, VideoOptions o, MediaInfo mi, string output, string workDir, string fmt)
    {
        var vf = string.Join(",", VideoFilters(o, mi, workDir, forGif: true));
        if (fmt == "gif")
            a.AddRange(new[] { "-filter_complex", $"[0:v]{vf},split[a][b];[a]palettegen=stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=4", "-loop", "0", "-f", "gif", output });
        else
            a.AddRange(new[] { "-vf", vf, "-plays", "0", "-c:v", "apng", "-f", "apng", output });
        return a;
    }

    // ---------------- audio ----------------
    public record AudioFormat(string Key, string Codec, string Muxer, string Ext, bool Lossless);
    public static readonly Dictionary<string, AudioFormat> AudioFormats = new()
    {
        ["mp3"] = new("mp3", "mp3", "mp3", "mp3", false), ["wav"] = new("wav", "pcm_s16le", "wav", "wav", true),
        ["flac"] = new("flac", "flac", "flac", "flac", true), ["aac"] = new("aac", "aac", "adts", "aac", false),
        ["m4a"] = new("m4a", "aac", "ipod", "m4a", false), ["wma"] = new("wma", "wmav2", "asf", "wma", false),
        ["ogg"] = new("ogg", "vorbis", "ogg", "ogg", false), ["opus"] = new("opus", "opus", "opus", "opus", false),
        ["aiff"] = new("aiff", "pcm_s16be", "aiff", "aiff", true), ["alac"] = new("alac", "alac", "ipod", "m4a", true),
        ["amr"] = new("amr", "amr_nb", "amr", "amr", false), ["ac3"] = new("ac3", "ac3", "ac3", "ac3", false),
        ["dts"] = new("dts", "dts", "dts", "dts", false), ["wv"] = new("wv", "wavpack", "wv", "wv", true),
        ["tta"] = new("tta", "tta", "tta", "tta", true), ["caf"] = new("caf", "alac", "caf", "caf", true),
    };

    public static List<string> AudioArgs(Job job, AudioOptions o, string input, MediaInfo mi, string output)
    {
        if (!AudioFormats.TryGetValue(o.Format, out var af)) throw new ConvertException("Формат " + o.Format.ToUpperInvariant() + " не поддерживается для записи");
        if (mi != null && !mi.HasAudio) throw new ConvertException("В файле нет звуковой дорожки");
        var a = new List<string> { "-hide_banner", "-y", "-progress", "pipe:1", "-nostats" };
        if (o.TrimStart > 0) a.AddRange(new[] { "-ss", N(o.TrimStart) });
        a.AddRange(new[] { "-i", input });
        if (o.TrimEnd > 0 && o.TrimEnd > o.TrimStart) a.AddRange(new[] { "-t", N(o.TrimEnd - o.TrimStart) });
        a.AddRange(new[] { "-map", "0:a:0", "-vn", "-sn" });
        AudioCore(a, job, o, af, mi);
        a.AddRange(new[] { "-f", af.Muxer, output });
        return a;
    }

    public static void AudioCore(List<string> a, Job job, AudioOptions o, AudioFormat af, MediaInfo mi)
    {
        var srcKey = mi?.ACodec != null && SourceToKey.TryGetValue(mi.ACodec, out var sk) ? sk : null;
        bool noProcessing = !o.Normalize && o.SampleRate == 0 && o.Channels == 0 && o.BitDepth == 0;
        if (o.CopyIfPossible && noProcessing && srcKey == af.Codec && af.Codec is not ("pcm_s16le" or "pcm_s16be"))
        {
            a.AddRange(new[] { "-c:a", "copy" }); job.Note = "Без перекодирования — качество 1:1"; return;
        }
        if (af.Lossless && mi?.ACodec is "mp3" or "aac" or "opus" or "vorbis" or "wmav2" or "ac3")
            job.Note = "Формат без потерь сохранит текущее качество, но не улучшит его";
        var (enc, extra) = AudioEncoder(af.Codec, o.Bitrate, o.BitDepth, mi);
        a.AddRange(new[] { "-c:a", enc }); a.AddRange(extra);
        if (o.Normalize) a.AddRange(new[] { "-af", "loudnorm=I=-16:TP=-1.5:LRA=11" });
        int sr = o.SampleRate;
        int src = mi?.SampleRate ?? 0;
        if (enc == "libopus" && sr == 0 && src is not (48000 or 24000 or 16000 or 12000 or 8000)) sr = 48000;
        if (enc is "ac3" or "dca" or "mp2" && (sr == 0 ? src : sr) is not (48000 or 44100 or 32000)) sr = 48000;
        if (enc == "wmav2" && (sr == 0 ? src : sr) > 48000) sr = 48000;
        if (enc == "libmp3lame" && (sr == 0 ? src : sr) > 48000) sr = 48000;
        if (enc == "libopus" && sr is not (0 or 48000 or 24000 or 16000 or 12000 or 8000)) sr = 48000;
        if (o.Normalize && sr == 0) sr = src > 0 && src <= 96000 ? src : 48000;
        if (enc != "libopencore_amrnb" && sr > 0) a.AddRange(new[] { "-ar", sr.ToString() });
        int ch = o.Channels;
        if (ch == 0 && (mi?.Channels ?? 0) > 2 && enc is "libmp3lame" or "wmav2" or "libopencore_amrnb" or "mp2") ch = 2;
        if (enc != "libopencore_amrnb" && ch > 0) a.AddRange(new[] { "-ac", ch.ToString() });
        if (o.Threads > 0) a.AddRange(new[] { "-threads", o.Threads.ToString() });
    }

    // ---------------- merge ----------------
    public static async Task<List<string>> MergeVideoArgs(Job job, VideoOptions o, List<string> inputs, List<MediaInfo> infos, string output, string workDir)
    {
        var fmt = o.Format.ToLowerInvariant();
        if (!Containers.TryGetValue(fmt, out var c) || fmt is "gif" or "apng") throw new ConvertException("Для объединения выберите видеоформат (MP4, MKV, …)");
        var first = infos.FirstOrDefault(i => i?.HasVideo == true) ?? throw new ConvertException("Нет видео для объединения");
        int W = o.Width > 0 ? o.Width : first.Width, H = o.Height > 0 ? o.Height : first.Height;
        if (o.Width > 0 && o.Height == 0) H = (int)Math.Round(o.Width * (double)first.Height / first.Width);
        if (o.Height > 0 && o.Width == 0) W = (int)Math.Round(o.Height * (double)first.Width / first.Height);
        W = W / 2 * 2; H = H / 2 * 2;
        double fps = o.Fps > 0 ? o.Fps : first.Fps > 0 ? Math.Min(first.Fps, 60) : 30;
        var a = new List<string> { "-hide_banner", "-y", "-progress", "pipe:1", "-nostats" };
        foreach (var i in inputs) a.AddRange(new[] { "-i", i });
        bool audio = o.Audio != "remove" && c.DefAudio != null;
        var nulls = new Dictionary<int, int>();
        if (audio)
            for (int i = 0; i < inputs.Count; i++)
                if (infos[i]?.HasAudio != true) { nulls[i] = inputs.Count + nulls.Count; a.AddRange(new[] { "-f", "lavfi", "-t", N(Math.Max(0.1, infos[i]?.Duration ?? 1)), "-i", "anullsrc=r=48000:cl=stereo" }); }
        var fc = new System.Text.StringBuilder(); var cat = new System.Text.StringBuilder();
        for (int i = 0; i < inputs.Count; i++)
        {
            fc.Append($"[{i}:v:0]scale={W}:{H}:force_original_aspect_ratio=decrease:flags=lanczos,pad={W}:{H}:(ow-iw)/2:(oh-ih)/2:black,setsar=1,fps={N(fps)},format=yuv420p[v{i}];");
            cat.Append($"[v{i}]");
            if (audio) { var src = nulls.TryGetValue(i, out var ni) ? $"[{ni}:a]" : $"[{i}:a:0]"; fc.Append($"{src}aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo[a{i}];"); cat.Append($"[a{i}]"); }
        }
        fc.Append(cat).Append($"concat=n={inputs.Count}:v=1:a={(audio ? 1 : 0)}[v][a0]");
        if (audio && o.Normalize) fc.Append(";[a0]loudnorm=I=-16:TP=-1.5:LRA=11,aresample=48000[a]"); else if (audio) fc.Append(";[a0]anull[a]");
        a.AddRange(new[] { "-filter_complex", fc.ToString(), "-map", "[v]" });
        if (audio) a.AddRange(new[] { "-map", "[a]" });
        var codec = o.Codec is "auto" or "copy" || !c.Video.Contains(o.Codec) ? c.DefVideo : o.Codec;
        var (enc, vendor) = await Encoder(codec, o.Hardware);
        if (vendor != null) job.Note = "GPU " + vendor;
        a.AddRange(new[] { "-c:v", enc });
        QualityArgs(a, enc, o, infos.Sum(i => i?.Duration ?? 0), audio ? o.AudioBitrate : 0);
        SpeedArgs(a, enc, o.Speed);
        if (enc == "prores_ks") a.AddRange(new[] { "-pix_fmt", "yuv422p10le" }); else if (enc == "dnxhd") a.AddRange(new[] { "-pix_fmt", "yuv422p" }); else if (enc.EndsWith("_qsv")) a.AddRange(new[] { "-pix_fmt", "nv12" }); else a.AddRange(new[] { "-pix_fmt", "yuv420p" });
        if (enc == "mpeg4" && fmt is "avi" or "xvid") a.AddRange(new[] { "-vtag", "XVID" });
        if (enc == "mpeg4" && fmt == "divx") a.AddRange(new[] { "-vtag", "DIVX" });
        if (enc == "libx265" && fmt is "mp4" or "mov" or "m4v") a.AddRange(new[] { "-tag:v", "hvc1" });
        if (audio)
        {
            var akey = o.Audio is "auto" or "copy" || !(c.Audio.Contains("*") || c.Audio.Contains(o.Audio)) ? c.DefAudio : o.Audio;
            var (aenc, extra) = AudioEncoder(akey, o.AudioBitrate, 0, null);
            a.AddRange(new[] { "-c:a", aenc }); a.AddRange(extra);
            if (aenc == "libopencore_amrnb") { } else a.AddRange(new[] { "-ar", "48000" });
        }
        if (o.Threads > 0) a.AddRange(new[] { "-threads", o.Threads.ToString() });
        if (fmt is "mp4" or "mov" or "m4v") a.AddRange(new[] { "-movflags", "+faststart" });
        if (fmt == "m2ts") a.AddRange(new[] { "-mpegts_m2ts_mode", "1" });
        a.AddRange(new[] { "-f", c.Muxer, output });
        return a;
    }

    public static List<string> MergeAudioArgs(Job job, AudioOptions o, List<string> inputs, List<MediaInfo> infos, string output)
    {
        if (!AudioFormats.TryGetValue(o.Format, out var af)) throw new ConvertException("Формат " + o.Format + " не поддерживается для записи");
        var a = new List<string> { "-hide_banner", "-y", "-progress", "pipe:1", "-nostats" };
        foreach (var i in inputs) a.AddRange(new[] { "-i", i });
        var fc = new System.Text.StringBuilder(); var cat = new System.Text.StringBuilder();
        int sr = o.SampleRate > 0 ? o.SampleRate : infos.FirstOrDefault(x => x?.SampleRate > 0)?.SampleRate ?? 44100;
        for (int i = 0; i < inputs.Count; i++)
        {
            if (infos[i]?.HasAudio != true) throw new ConvertException("Нет звука в " + Path.GetFileName(inputs[i]));
            fc.Append($"[{i}:a:0]aresample={sr},aformat=sample_fmts=fltp:channel_layouts=stereo[a{i}];"); cat.Append($"[a{i}]");
        }
        fc.Append(cat).Append($"concat=n={inputs.Count}:v=0:a=1[out]");
        a.AddRange(new[] { "-filter_complex", fc.ToString(), "-map", "[out]" });
        var tmp = Json.Clone(o); tmp.SampleRate = o.SampleRate > 0 ? o.SampleRate : sr; tmp.CopyIfPossible = false;
        AudioCore(a, job, tmp, af, null);
        a.AddRange(new[] { "-f", af.Muxer, output });
        return a;
    }

    // ---------------- estimate ----------------
    /// <summary>Approximate result size in bytes.</summary>
    public static long Estimate(VideoOptions o, MediaInfo mi)
    {
        if (mi == null || mi.Duration <= 0) return 0;
        double dur = mi.Duration;
        if (o.TrimEnd > 0 && o.TrimEnd > o.TrimStart) dur = o.TrimEnd - o.TrimStart; else if (o.TrimStart > 0) dur = Math.Max(0, dur - o.TrimStart);
        double aK = o.Audio == "remove" || !mi.HasAudio ? 0 : o.AudioBitrate;
        if (o.Mode == QualityMode.TargetSize) return (long)(o.TargetSizeMb * 1048576);
        if (o.Mode == QualityMode.Bitrate) return (long)((o.BitrateKbps + aK) * 1000 / 8 * dur);
        if (o.Codec == "copy") return mi.Size;
        int w = o.Width > 0 ? o.Width : mi.Width, h = o.Height > 0 ? o.Height : (o.Width > 0 && mi.Width > 0 ? o.Width * mi.Height / mi.Width : mi.Height);
        double fps = o.Fps > 0 ? o.Fps : mi.Fps > 0 ? mi.Fps : 25;
        var codec = o.Codec == "auto" && Containers.TryGetValue(o.Format, out var c) ? c.DefVideo : o.Codec;
        if (o.Format is "gif" or "apng") { w = o.Width > 0 ? o.Width : Math.Min(480, w); h = mi.Width > 0 ? w * mi.Height / mi.Width : h; return (long)(w * h * Math.Min(fps, 15) * dur * (o.Format == "gif" ? 0.12 : 0.35)); }
        double bpp = codec switch { "hevc" => 0.045, "av1" => 0.035, "vp9" => 0.05, "vp8" => 0.09, "mpeg2" => 0.2, "mpeg4" or "wmv" or "theora" => 0.13, "prores" => 1.6, "dnxhd" => 1.4, _ => 0.07 };
        double qf = Math.Pow(2, (o.Quality - 70) / 15.0);
        double vbits = w * h * fps * bpp * qf;
        return (long)((vbits / 1000 + aK) * 1000 / 8 * dur);
    }

    public static long EstimateAudio(AudioOptions o, MediaInfo mi)
    {
        if (mi == null || mi.Duration <= 0) return 0;
        double dur = mi.Duration;
        if (o.TrimEnd > 0 && o.TrimEnd > o.TrimStart) dur = o.TrimEnd - o.TrimStart; else if (o.TrimStart > 0) dur = Math.Max(0, dur - o.TrimStart);
        int sr = o.SampleRate > 0 ? o.SampleRate : mi.SampleRate > 0 ? mi.SampleRate : 44100;
        int ch = o.Channels > 0 ? o.Channels : Math.Max(1, Math.Min(mi.Channels, 8));
        int bits = o.BitDepth > 0 ? o.BitDepth : 16;
        double pcm = sr * ch * bits / 8.0 * dur;
        return o.Format switch
        {
            "wav" or "aiff" => (long)pcm, "flac" or "alac" or "caf" or "wv" or "tta" => (long)(pcm * 0.6),
            "amr" => (long)(12200 / 8.0 * dur), "dts" => (long)(Math.Clamp(o.Bitrate * 4, 320, 1509) * 125 * dur),
            _ => (long)(o.Bitrate * 125 * dur)
        };
    }
}
