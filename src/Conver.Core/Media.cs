using System.Globalization;
using System.Text.Json;

namespace Conver.Core;

/// <summary>What ffprobe says about a media file.</summary>
public class MediaInfo
{
    public double Duration; public long Size; public long Bitrate;
    public bool HasVideo, HasAudio; public int Width, Height; public double Fps; public string VCodec, ACodec, Container;
    public int SampleRate, Channels, AudioBitrate, BitsPerSample; public int Rotation;
    public string Summary => string.Join(" · ", new[] {
        HasVideo ? $"{Width}×{Height}" : null, HasVideo && Fps > 0 ? $"{Fps:0.##} fps" : null, VCodec?.ToUpperInvariant(),
        HasAudio ? $"{ACodec?.ToUpperInvariant()} {(SampleRate > 0 ? SampleRate / 1000.0 + " кГц" : "")} {(Channels == 1 ? "моно" : Channels == 2 ? "стерео" : Channels > 2 ? Channels + " кан." : "")}".Trim() : null,
        Duration > 0 ? Fmt.Time(Duration) : null }.Where(x => !string.IsNullOrWhiteSpace(x)));
}

public static class Probe
{
    static readonly Dictionary<string, MediaInfo> Cache = new();
    public static async Task<MediaInfo> Media(string path, CancellationToken ct = default)
    {
        var key = path + "|" + File.GetLastWriteTimeUtc(path).Ticks;
        lock (Cache) if (Cache.TryGetValue(key, out var c)) return c;
        if (Engines.FFprobe == null) return null;
        var r = await Engines.Run(Engines.FFprobe, new[] { "-v", "error", "-print_format", "json", "-show_format", "-show_streams", path }, ct);
        if (r.Code != 0 || string.IsNullOrWhiteSpace(r.Out)) return null;
        var mi = new MediaInfo { Size = new FileInfo(path).Length };
        using var doc = JsonDocument.Parse(r.Out);
        var root = doc.RootElement;
        if (root.TryGetProperty("format", out var f))
        {
            mi.Duration = D(f, "duration"); mi.Bitrate = (long)D(f, "bit_rate"); mi.Container = S(f, "format_name");
        }
        if (root.TryGetProperty("streams", out var ss))
            foreach (var s in ss.EnumerateArray())
            {
                var type = S(s, "codec_type");
                if (type == "video" && !mi.HasVideo)
                {
                    var disp = s.TryGetProperty("disposition", out var dp) && dp.TryGetProperty("attached_pic", out var ap) && ap.GetInt32() == 1;
                    if (disp) continue; // cover art in audio files
                    mi.HasVideo = true; mi.VCodec = S(s, "codec_name"); mi.Width = (int)D(s, "width"); mi.Height = (int)D(s, "height");
                    var fr = S(s, "avg_frame_rate") ?? S(s, "r_frame_rate");
                    if (fr != null && fr.Contains('/')) { var p = fr.Split('/'); if (double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var den) && den > 0) mi.Fps = double.Parse(p[0], CultureInfo.InvariantCulture) / den; }
                    if (s.TryGetProperty("tags", out var tg) && tg.TryGetProperty("rotate", out var rot) && int.TryParse(rot.GetString(), out var rr)) mi.Rotation = rr;
                    if (mi.Duration <= 0) mi.Duration = D(s, "duration");
                }
                else if (type == "audio" && !mi.HasAudio)
                {
                    mi.HasAudio = true; mi.ACodec = S(s, "codec_name"); mi.SampleRate = (int)D(s, "sample_rate"); mi.Channels = (int)D(s, "channels");
                    mi.AudioBitrate = (int)D(s, "bit_rate"); mi.BitsPerSample = (int)D(s, "bits_per_raw_sample"); if (mi.BitsPerSample == 0) mi.BitsPerSample = (int)D(s, "bits_per_sample");
                    if (mi.Duration <= 0) mi.Duration = D(s, "duration");
                }
            }
        lock (Cache) Cache[key] = mi;
        return mi;
    }
    static string S(JsonElement e, string n) => e.TryGetProperty(n, out var v) ? v.ValueKind == JsonValueKind.String ? v.GetString() : v.ToString() : null;
    static double D(JsonElement e, string n) => double.TryParse(S(e, n), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;

    public record ImageInfo(int Width, int Height, string Format, int Frames, double Dpi);
    public static async Task<ImageInfo> Image(string path, CancellationToken ct = default)
    {
        if (Engines.Magick == null) return null;
        var r = await Engines.Run(Engines.Magick, new[] { "identify", "-ping", "-format", "%w %h %m %x\\n", path }, ct);
        if (r.Code != 0) return null;
        var lines = r.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0) return null;
        var p = lines[0].Trim().Split(' ');
        double.TryParse(p.ElementAtOrDefault(3), NumberStyles.Float, CultureInfo.InvariantCulture, out var dpi);
        return new ImageInfo(int.Parse(p[0]), int.Parse(p[1]), p.ElementAtOrDefault(2), lines.Length, dpi);
    }
}

public static class Fmt
{
    public static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public static string Time(double s)
    {
        if (s <= 0 || double.IsNaN(s)) return "0:00";
        var t = TimeSpan.FromSeconds(s);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }
    public static string Size(long b) => b <= 0 ? "—" : b < 1 << 20 ? $"{b / 1024.0:0} КБ" : b < 1L << 30 ? $"{b / 1048576.0:0.0} МБ" : $"{b / 1073741824.0:0.00} ГБ";
    public static string N(double d) => d.ToString("0.###", Inv);
    public static double ParseTime(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return 0;
        s = s.Trim().Replace(',', '.');
        var parts = s.Split(':'); double t = 0;
        foreach (var p in parts) t = t * 60 + (double.TryParse(p, NumberStyles.Float, Inv, out var v) ? v : 0);
        return t;
    }
}
