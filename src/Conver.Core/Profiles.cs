namespace Conver.Core;

public record Profile(string Name, Category Cat, object Options, string Hint = null, bool BuiltIn = true);

/// <summary>Ready-made settings for platforms and typical tasks, plus "automatic" settings from the source file.</summary>
public static class Profiles
{
    static VideoOptions V(Action<VideoOptions> f) { var o = new VideoOptions(); f(o); return o; }
    static AudioOptions A(Action<AudioOptions> f) { var o = new AudioOptions(); f(o); return o; }
    static ImageOptions I(Action<ImageOptions> f) { var o = new ImageOptions(); f(o); return o; }

    public static readonly List<Profile> BuiltIn = new()
    {
        new("YouTube 1080p", Category.Video, V(o => { o.Format = "mp4"; o.Codec = "h264"; o.Height = 1080; o.Quality = 78; o.AudioBitrate = 192; o.Speed = "slow"; }), "H.264, 1080p, AAC 192k"),
        new("YouTube 4K", Category.Video, V(o => { o.Format = "mp4"; o.Codec = "h264"; o.Height = 2160; o.Quality = 80; o.AudioBitrate = 256; }), "H.264, 2160p"),
        new("TikTok / Reels / Shorts (9:16)", Category.Video, V(o => { o.Format = "mp4"; o.Codec = "h264"; o.Width = 1080; o.Height = 1920; o.Fps = 30; o.Quality = 75; o.AudioBitrate = 160; }), "1080×1920, 30 fps"),
        new("Instagram пост (1:1)", Category.Video, V(o => { o.Format = "mp4"; o.Codec = "h264"; o.Width = 1080; o.Height = 1080; o.Fps = 30; o.Quality = 72; }), "1080×1080"),
        new("Instagram (4:5)", Category.Video, V(o => { o.Format = "mp4"; o.Codec = "h264"; o.Width = 1080; o.Height = 1350; o.Fps = 30; o.Quality = 72; }), "1080×1350"),
        new("Telegram", Category.Video, V(o => { o.Format = "mp4"; o.Codec = "h264"; o.Height = 720; o.Quality = 65; o.AudioBitrate = 128; }), "720p, компактно"),
        new("WhatsApp (до 16 МБ)", Category.Video, V(o => { o.Format = "mp4"; o.Codec = "h264"; o.Height = 480; o.Mode = QualityMode.TargetSize; o.TargetSizeMb = 15; o.AudioBitrate = 96; }), "480p, ≤16 МБ"),
        new("Discord (до 10 МБ)", Category.Video, V(o => { o.Format = "mp4"; o.Codec = "h264"; o.Height = 720; o.Mode = QualityMode.TargetSize; o.TargetSizeMb = 9.5; o.AudioBitrate = 96; }), "≤10 МБ"),
        new("Сжать без заметной потери (H.265)", Category.Video, V(o => { o.Format = "mp4"; o.Codec = "hevc"; o.Quality = 70; o.Speed = "slow"; }), "в 2–3 раза меньше"),
        new("Архив AV1", Category.Video, V(o => { o.Format = "mkv"; o.Codec = "av1"; o.Quality = 68; o.Audio = "opus"; o.AudioBitrate = 128; }), "максимальное сжатие"),
        new("Монтаж: Apple ProRes 422 HQ", Category.Video, V(o => { o.Format = "mov"; o.Codec = "prores"; o.Quality = 90; o.Audio = "pcm_s16le"; }), "для Premiere / Final Cut"),
        new("Монтаж: DNxHR HQ", Category.Video, V(o => { o.Format = "mov"; o.Codec = "dnxhd"; o.Quality = 85; o.Audio = "pcm_s16le"; }), "для DaVinci / Avid"),
        new("Веб WebM (VP9)", Category.Video, V(o => { o.Format = "webm"; o.Codec = "vp9"; o.Quality = 70; }), "для сайтов"),
        new("GIF для мессенджеров", Category.Video, V(o => { o.Format = "gif"; o.Width = 480; o.Fps = 12; }), "480px, 12 fps"),
        new("DVD (MPEG-2)", Category.Video, V(o => { o.Format = "vob"; o.Codec = "mpeg2"; o.Width = 720; o.Height = 576; o.Fps = 25; o.Mode = QualityMode.Bitrate; o.BitrateKbps = 6000; }), "PAL 720×576"),

        new("MP3 320 кбит/с", Category.Audio, A(o => { o.Format = "mp3"; o.Bitrate = 320; })),
        new("MP3 192 кбит/с", Category.Audio, A(o => { o.Format = "mp3"; o.Bitrate = 192; })),
        new("FLAC без потерь", Category.Audio, A(o => { o.Format = "flac"; })),
        new("Для iPhone (M4A AAC 256)", Category.Audio, A(o => { o.Format = "m4a"; o.Bitrate = 256; })),
        new("Подкаст (MP3 моно, громкость)", Category.Audio, A(o => { o.Format = "mp3"; o.Bitrate = 96; o.Channels = 1; o.Normalize = true; o.SampleRate = 44100; })),
        new("Голосовое (OPUS 32k)", Category.Audio, A(o => { o.Format = "opus"; o.Bitrate = 32; o.Channels = 1; })),
        new("Студия WAV 24 бит / 48 кГц", Category.Audio, A(o => { o.Format = "wav"; o.BitDepth = 24; o.SampleRate = 48000; })),

        new("Для сайта (WEBP 1920)", Category.Image, I(o => { o.Format = "webp"; o.Width = 1920; o.Quality = 82; o.Strip = true; })),
        new("Сжать JPG (85%)", Category.Image, I(o => { o.Format = "jpg"; o.Quality = 85; o.Strip = true; })),
        new("Instagram (1080×1350)", Category.Image, I(o => { o.Format = "jpg"; o.Width = 1080; o.Height = 1350; o.Quality = 92; })),
        new("Значок ICO", Category.Image, I(o => { o.Format = "ico"; })),
        new("Печать (TIFF 300 DPI)", Category.Image, I(o => { o.Format = "tiff"; o.Dpi = 300; })),
        new("Прозрачный фон (PNG)", Category.Image, I(o => { o.Format = "png"; o.Background = "transparent"; })),
        new("Современный AVIF", Category.Image, I(o => { o.Format = "avif"; o.Quality = 60; })),
    };

    /// <summary>"Подобрать автоматически" from the source.</summary>
    public static VideoOptions AutoVideo(MediaInfo mi, VideoOptions current)
    {
        var o = Json.Clone(current ?? new VideoOptions());
        o.Codec = "auto"; o.Mode = QualityMode.Quality; o.Width = 0; o.Height = 0; o.Fps = 0; o.Audio = "auto";
        if (mi == null) return o;
        if (mi.Height > 2160) { o.Height = 2160; }
        if (mi.Fps > 60) o.Fps = 60;
        o.Quality = mi.Height >= 2160 ? 72 : mi.Height >= 1080 ? 75 : 78;
        if (o.Format is "mp4" or "mkv" or "mov" && mi.Height >= 2160) o.Codec = "hevc";
        o.AudioBitrate = mi.AudioBitrate > 0 ? Math.Clamp(mi.AudioBitrate / 1000, 96, 256) : 192;
        return o;
    }
    public static AudioOptions AutoAudio(MediaInfo mi, AudioOptions current)
    {
        var o = Json.Clone(current ?? new AudioOptions());
        o.SampleRate = 0; o.Channels = 0; o.BitDepth = 0; o.Normalize = false;
        if (mi == null) return o;
        bool lossless = mi.ACodec is "flac" or "alac" or "wavpack" or "tta" or "ape" || (mi.ACodec?.StartsWith("pcm") ?? false);
        if (lossless && o.Format is not ("flac" or "wav" or "aiff" or "alac" or "wv" or "tta" or "caf")) o.Bitrate = 320;
        else o.Bitrate = mi.AudioBitrate > 0 ? Math.Clamp((int)Math.Round(mi.AudioBitrate / 1000.0 / 32) * 32, 96, 320) : 192;
        return o;
    }
}
