using System.ComponentModel;
using System.Diagnostics;

namespace Conver.Core;

public enum JobKind { Convert, MergeVideo, MergeAudio, ExtractAudio, ImagesToGif, ImagesToPdf }
public enum JobStatus { Waiting, Running, Paused, Done, Failed, Canceled }

public class Job : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler PropertyChanged;
    void On(params string[] n) { foreach (var x in n) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(x)); }

    public Guid Id { get; } = Guid.NewGuid();
    public JobKind Kind { get; set; }
    public Category Category { get; set; }
    public List<string> Inputs { get; set; } = new();
    public string OutputDir { get; set; }
    public string NamePattern { get; set; } = "{name}";
    public object Options { get; set; }      // VideoOptions / AudioOptions / ImageOptions / DocOptions
    public List<string> Outputs { get; } = new();
    public DateTime Created { get; } = DateTime.Now;
    public DateTime? Started, Finished;
    internal Process Proc;
    internal CancellationTokenSource Cts;

    JobStatus _st; public JobStatus Status { get => _st; set { _st = value; On(nameof(Status), nameof(StatusText), nameof(CanRetry), nameof(CanCancel), nameof(IsActive), nameof(Busy)); } }
    double _p; public double Progress { get => _p; set { _p = Math.Clamp(value, 0, 1); On(nameof(Progress), nameof(ProgressPercent), nameof(StatusText)); } }
    bool _ind; public bool Indeterminate { get => _ind; set { _ind = value; On(nameof(Indeterminate), nameof(Busy)); } }
    string _err; public string Error { get => _err; set { _err = value; On(nameof(Error), nameof(StatusText)); } }
    string _note; public string Note { get => _note; set { _note = value; On(nameof(Note)); } }
    string _speed; public string Speed { get => _speed; set { _speed = value; On(nameof(Speed), nameof(StatusText)); } }

    public string Title => Kind switch
    {
        JobKind.MergeVideo => $"Объединение видео ({Inputs.Count})",
        JobKind.MergeAudio => $"Объединение аудио ({Inputs.Count})",
        JobKind.ImagesToGif => $"GIF из изображений ({Inputs.Count})",
        JobKind.ImagesToPdf => $"PDF из изображений ({Inputs.Count})",
        JobKind.ExtractAudio => "Звук из " + Path.GetFileName(Inputs[0]),
        _ => Path.GetFileName(Inputs[0])
    };
    public string TargetFormat => Options switch { VideoOptions v => v.Format, AudioOptions a => a.Format, ImageOptions i => i.Format, DocOptions d => d.Format, _ => "" };
    public string Route => $"{(Inputs.Count > 1 ? Inputs.Count + " файлов" : Formats.Ext(Inputs[0]).ToUpperInvariant())} → {TargetFormat.ToUpperInvariant()}";
    public int ProgressPercent => (int)Math.Round(Progress * 100);
    public bool CanRetry => Status is JobStatus.Failed or JobStatus.Canceled;
    public bool CanCancel => Status is JobStatus.Waiting or JobStatus.Running or JobStatus.Paused;
    public bool IsActive => Status is JobStatus.Running;
    public bool Busy => Status == JobStatus.Running && Indeterminate;
    public long InputSize => Inputs.Sum(p => { try { return new FileInfo(p).Length; } catch { return 0L; } });
    public long OutputSize => Outputs.Sum(p => { try { return new FileInfo(p).Length; } catch { return 0L; } });
    public string StatusText => Status switch
    {
        JobStatus.Waiting => "В очереди",
        JobStatus.Running => Indeterminate ? "Конвертация…" + (Speed != null ? "  " + Speed : "") : $"{ProgressPercent}%" + (Speed != null ? "  ·  " + Speed : ""),
        JobStatus.Paused => $"Пауза · {ProgressPercent}%",
        JobStatus.Done => $"Готово · {Fmt.Size(OutputSize)}" + (InputSize > 0 && OutputSize > 0 ? $" ({(OutputSize * 100.0 / InputSize):0}% от исходного)" : ""),
        JobStatus.Failed => "Ошибка: " + Error,
        _ => "Отменено"
    };
    public void Changed() => On(nameof(StatusText), nameof(Title));
}
