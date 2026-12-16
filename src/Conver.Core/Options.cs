using System.Text.Json;

namespace Conver.Core;

public enum QualityMode { Quality, Bitrate, TargetSize }
public enum AspectMode { Pad, Crop, Stretch }

public class VideoOptions
{
    public string Format = "mp4";
    public string Codec = "auto";            // auto, h264, hevc, av1, vp8, vp9, mpeg2, mpeg4, prores, dnxhd, wmv, copy
    public string Hardware = "auto";         // auto, cpu, NVIDIA, Intel, AMD
    public QualityMode Mode = QualityMode.Quality;
    public int Quality = 70;                 // 0..100 (higher = better)
    public int BitrateKbps = 5000;
    public double TargetSizeMb = 50;
    public string Speed = "medium";          // fastest, fast, medium, slow, slowest
    public int Width, Height;                // 0 = keep
    public double Fps;                       // 0 = keep
    public string Aspect = "keep";           // keep, 16:9, 4:3, 1:1, 9:16, 21:9, 4:5
    public AspectMode AspectFit = AspectMode.Pad;
    public double TrimStart, TrimEnd;        // seconds, 0 = none
    public double SplitMinutes;              // 0 = no split
    public string Audio = "auto";            // auto, copy, remove, aac, mp3, opus, ac3, flac
    public int AudioBitrate = 192;
    public bool Normalize;
    public int Rotate;                       // 0, 90, 180, 270
    public bool FlipH, FlipV;
    public string WatermarkText; public string WatermarkImage; public string WatermarkPos = "br"; public int WatermarkOpacity = 70; public int WatermarkSize = 5;
    public int Threads;                      // 0 = auto
    public bool CopyIfPossible = true;
}

public class AudioOptions
{
    public string Format = "mp3";
    public int Bitrate = 192;                // kbps (lossy)
    public int SampleRate;                   // 0 = keep
    public int Channels;                     // 0 = keep, 1 = mono, 2 = stereo
    public int BitDepth;                     // 0 = auto (16 or source), 24
    public bool Normalize;
    public double TrimStart, TrimEnd;
    public bool CopyIfPossible = true;
    public int Threads;
}

public class ImageOptions
{
    public string Format = "jpg";
    public int Width, Height;                // 0 = keep
    public int ScalePercent;                 // 0 = not used
    public bool KeepAspect = true;
    public int Quality = 90;
    public int Rotate; public bool FlipH, FlipV;
    public string Colorspace = "keep";       // keep, sRGB, CMYK, Gray
    public string IccProfile;
    public int Dpi;                          // 0 = keep
    public bool Strip;                       // remove metadata
    public string Background = "keep";       // keep, transparent, color
    public string BackgroundColor = "#FFFFFF";
    public int BackgroundFuzz = 12;          // %
    public int GifDelay = 50;                // ms per frame (GIF from images)
    public int Threads;
}

public class DocOptions
{
    public string Format = "pdf";
    public int ImageDpi = 150;               // PDF → images
    public string Engine = "auto";           // auto, soffice, pandoc, calibre, poppler
}

public static class Json
{
    static readonly JsonSerializerOptions O = new() { IncludeFields = true, WriteIndented = false };
    public static string Write<T>(T v) => JsonSerializer.Serialize(v, O);
    public static T Read<T>(string s) => string.IsNullOrEmpty(s) ? default : JsonSerializer.Deserialize<T>(s, O);
    public static T Clone<T>(T v) => Read<T>(Write(v));
}
