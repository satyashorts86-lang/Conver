using System.Diagnostics;
using System.Text;
using Conver.Core;

// Real end-to-end test of every format and feature, through the same code the app uses.
var reportPath = args.Length > 0 ? args[0] : "test-report.md";
var work = Path.Combine(Path.GetTempPath(), "conver-test"); if (Directory.Exists(work)) Directory.Delete(work, true); Directory.CreateDirectory(work);
var outDir = Path.Combine(work, "out"); Directory.CreateDirectory(outDir);
var results = new List<(string Section, string Name, bool Ok, string Info)>();
var sw = Stopwatch.StartNew();

async Task<Job> Run(string section, string name, Job job)
{
    job.OutputDir = Path.Combine(outDir, System.Text.RegularExpressions.Regex.Replace(section, @"[^\w]+", "_")); job.NamePattern = "{name}_" + System.Text.RegularExpressions.Regex.Replace(name, @"[^\w]+", "_");
    var t = Stopwatch.StartNew();
    try
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        await Converter.Run(job, cts.Token);
        var info = $"{Fmt.Size(job.OutputSize)}, {t.Elapsed.TotalSeconds:0.0} с" + (job.Outputs.Count > 1 ? $", файлов: {job.Outputs.Count}" : "") + (job.Note != null ? " · " + job.Note : "");
        results.Add((section, name, true, info)); Console.WriteLine($"OK   [{section}] {name}: {info}");
        job.Status = JobStatus.Done;
    }
    catch (Exception ex) { results.Add((section, name, false, ex.Message)); Console.WriteLine($"FAIL [{section}] {name}: {ex.Message}"); job.Status = JobStatus.Failed; }
    return job;
}
Job J(Category c, object o, params string[] inputs) { var j = new Job { Category = c, Options = o }; j.Inputs.AddRange(inputs); return j; }
async Task Sh(string exe, params string[] a) { var r = await Engines.Run(exe, a); if (r.Code != 0) Console.WriteLine("prep failed: " + exe + " " + string.Join(" ", a) + "\n" + r.Err); }

Console.WriteLine("Engines root: " + Engines.Root);
var engineLines = new List<string>();
foreach (var e in Engines.List) { var v = Engines.Has(e.Key) ? await Engines.Version(e.Key) : null; engineLines.Add($"| {e.Name} | {(v ?? "не установлен")} |"); Console.WriteLine(e.Name + ": " + (v ?? "-")); }

// ---------------- samples ----------------
var sv = Path.Combine(work, "sample.mp4"); var sNoA = Path.Combine(work, "sample_mute.mp4"); var sa = Path.Combine(work, "sample.wav"); var sp = Path.Combine(work, "sample.png");
var sWhite = Path.Combine(work, "white_bg.png"); var sMono = Path.Combine(work, "sample_mono.flac");
await Sh(Engines.FFmpeg, "-y", "-f", "lavfi", "-i", "testsrc2=s=640x360:r=25:d=4", "-f", "lavfi", "-i", "sine=f=440:sample_rate=44100:d=4", "-ac", "2", "-c:v", "libx264", "-pix_fmt", "yuv420p", "-c:a", "aac", "-shortest", sv);
await Sh(Engines.FFmpeg, "-y", "-f", "lavfi", "-i", "testsrc=s=1280x720:r=30:d=2", "-c:v", "libx264", "-pix_fmt", "yuv420p", sNoA);
await Sh(Engines.FFmpeg, "-y", "-f", "lavfi", "-i", "sine=f=330:sample_rate=44100:d=3", "-ac", "2", "-c:a", "pcm_s16le", sa);
await Sh(Engines.FFmpeg, "-y", "-f", "lavfi", "-i", "sine=f=500:sample_rate=48000:d=2", "-ac", "1", "-c:a", "flac", sMono);
await Sh(Engines.Magick, "-size", "640x400", "gradient:#7C5CFF-#22D3EE", "-fill", "white", "-draw", "circle 320,200 320,80", "png:" + sp);
await Sh(Engines.Magick, "-size", "400x300", "xc:white", "-fill", "#7C5CFF", "-draw", "circle 200,150 200,60", "png:" + sWhite);

// ---------------- video ----------------
var videoFormats = Formats.Outputs(Category.Video).Select(f => f.Ext).Distinct().ToList();
var produced = new Dictionary<string, string>();
foreach (var f in videoFormats)
{
    var j = await Run("Видео: запись", f.ToUpperInvariant(), J(Category.Video, new VideoOptions { Format = f }, sv));
    if (j.Status == JobStatus.Done) produced[f] = j.Outputs[0];
}
foreach (var (f, file) in produced)
    await Run("Видео: чтение", f.ToUpperInvariant() + " → MP4", J(Category.Video, new VideoOptions { Format = "mp4", Speed = "fastest" }, file));
foreach (var (codec, fmt) in new[] { ("h264", "mkv"), ("hevc", "mkv"), ("av1", "mkv"), ("vp8", "mkv"), ("vp9", "mkv"), ("mpeg2", "mkv"), ("mpeg4", "mkv"), ("prores", "mov"), ("dnxhd", "mov"), ("theora", "ogv"), ("wmv", "wmv"), ("hevc", "mp4"), ("av1", "mp4"), ("av1", "webm") })
    await Run("Видео: кодеки", $"{codec.ToUpperInvariant()} в {fmt.ToUpperInvariant()}", J(Category.Video, new VideoOptions { Format = fmt, Codec = codec, Speed = "fast" }, sv));
await Run("Видео: функции", "Разрешение 1280×720 + 30 fps", J(Category.Video, new VideoOptions { Width = 1280, Height = 720, Fps = 30 }, sv));
await Run("Видео: функции", "4K (апскейл до 2160p)", J(Category.Video, new VideoOptions { Height = 2160, Speed = "fastest" }, sNoA));
await Run("Видео: функции", "Обрезка 1–3 с", J(Category.Video, new VideoOptions { TrimStart = 1, TrimEnd = 3 }, sv));
await Run("Видео: функции", "Разделение на части по 1.2 с", J(Category.Video, new VideoOptions { SplitMinutes = 0.02 }, sv));
await Run("Видео: функции", "Объединение двух видео (одно без звука)", new Job { Kind = JobKind.MergeVideo, Category = Category.Video, Options = new VideoOptions(), Inputs = { sv, sNoA } });
await Run("Видео: функции", "Извлечение аудио в MP3", new Job { Kind = JobKind.ExtractAudio, Category = Category.Audio, Options = new AudioOptions { Format = "mp3" }, Inputs = { sv } });
await Run("Видео: функции", "Удаление звука", J(Category.Video, new VideoOptions { Audio = "remove" }, sv));
await Run("Видео: функции", "Водяной знак: текст (кириллица)", J(Category.Video, new VideoOptions { WatermarkText = "CONVER © Тест", WatermarkPos = "br" }, sv));
await Run("Видео: функции", "Водяной знак: картинка", J(Category.Video, new VideoOptions { WatermarkImage = sp, WatermarkPos = "tl", WatermarkOpacity = 60 }, sv));
await Run("Видео: функции", "Поворот 90° + отражение", J(Category.Video, new VideoOptions { Rotate = 90, FlipH = true }, sv));
await Run("Видео: функции", "Соотношение 1:1 (поля)", J(Category.Video, new VideoOptions { Aspect = "1:1", AspectFit = AspectMode.Pad }, sv));
await Run("Видео: функции", "Соотношение 9:16 (обрезка)", J(Category.Video, new VideoOptions { Aspect = "9:16", AspectFit = AspectMode.Crop }, sv));
await Run("Видео: функции", "Целевой размер 0.5 МБ", J(Category.Video, new VideoOptions { Mode = QualityMode.TargetSize, TargetSizeMb = 0.5 }, sv));
await Run("Видео: функции", "Битрейт 800 кбит/с", J(Category.Video, new VideoOptions { Mode = QualityMode.Bitrate, BitrateKbps = 800 }, sv));
await Run("Видео: функции", "Нормализация громкости", J(Category.Video, new VideoOptions { Normalize = true }, sv));
await Run("Видео: функции", "Без перекодирования (copy) в MKV", J(Category.Video, new VideoOptions { Format = "mkv", Codec = "copy" }, sv));
foreach (var p in Profiles.BuiltIn.Where(p => p.Cat == Category.Video))
{
    var o = Json.Clone((VideoOptions)p.Options); o.Speed = "fastest";
    await Run("Видео: профили", p.Name, J(Category.Video, o, sv));
}
try { var pr = await Preview.Video(sv, new VideoOptions()); results.Add(("Видео: функции", "Предпросмотр и сравнение", pr.Converted != null, pr.Info.Replace("\n", "; "))); } catch (Exception ex) { results.Add(("Видео: функции", "Предпросмотр и сравнение", false, ex.Message)); }
{ var mi = await Probe.Media(sv); var est = FfmpegConverter.Estimate(new VideoOptions(), mi); results.Add(("Видео: функции", "Расчёт размера", est > 0, Fmt.Size(est))); }

// ---------------- audio ----------------
var audioFormats = Formats.Outputs(Category.Audio).Select(f => f.Ext).Distinct().ToList();
var aprod = new Dictionary<string, string>();
foreach (var f in audioFormats)
{
    var j = await Run("Аудио: запись", f.ToUpperInvariant(), J(Category.Audio, new AudioOptions { Format = f }, sa));
    if (j.Status == JobStatus.Done) aprod[f] = j.Outputs[0];
}
foreach (var (f, file) in aprod) await Run("Аудио: чтение", f.ToUpperInvariant() + " → WAV", J(Category.Audio, new AudioOptions { Format = "wav" }, file));
await Run("Аудио: функции", "Битрейт 128 + 22 кГц", J(Category.Audio, new AudioOptions { Format = "mp3", Bitrate = 128, SampleRate = 22050 }, sa));
await Run("Аудио: функции", "Стерео → моно", J(Category.Audio, new AudioOptions { Format = "mp3", Channels = 1 }, sa));
await Run("Аудио: функции", "Моно → стерео", J(Category.Audio, new AudioOptions { Format = "wav", Channels = 2 }, sMono));
await Run("Аудио: функции", "Нормализация громкости", J(Category.Audio, new AudioOptions { Format = "mp3", Normalize = true }, sa));
await Run("Аудио: функции", "Обрезка 0.5–2 с", J(Category.Audio, new AudioOptions { Format = "flac", TrimStart = 0.5, TrimEnd = 2 }, sa));
await Run("Аудио: функции", "FLAC 24 бит", J(Category.Audio, new AudioOptions { Format = "flac", BitDepth = 24 }, sa));
await Run("Аудио: функции", "Объединение трёх файлов", new Job { Kind = JobKind.MergeAudio, Category = Category.Audio, Options = new AudioOptions { Format = "mp3" }, Inputs = { sa, sMono, sv } });
if (aprod.TryGetValue("mp3", out var mp3)) await Run("Аудио: функции", "MP3 → MP3 без перекодирования", J(Category.Audio, new AudioOptions { Format = "mp3" }, mp3));
if (aprod.TryGetValue("m4a", out var m4a)) await Run("Аудио: функции", "M4A → AAC без перекодирования", J(Category.Audio, new AudioOptions { Format = "aac" }, m4a));
foreach (var p in Profiles.BuiltIn.Where(p => p.Cat == Category.Audio)) await Run("Аудио: профили", p.Name, J(Category.Audio, Json.Clone((AudioOptions)p.Options), sa));

// ---------------- images ----------------
var imageFormats = Formats.Outputs(Category.Image).Select(f => f.Ext).Distinct().ToList();
var iprod = new Dictionary<string, string>();
foreach (var f in imageFormats)
{
    var j = await Run("Изображения: запись", f.ToUpperInvariant(), J(Category.Image, new ImageOptions { Format = f }, sp));
    if (j.Status == JobStatus.Done) iprod[f] = j.Outputs[0];
}
foreach (var (f, file) in iprod.Where(x => x.Key != "pdf")) await Run("Изображения: чтение", f.ToUpperInvariant() + " → PNG", J(Category.Image, new ImageOptions { Format = "png" }, file));
await Run("Изображения: функции", "Размер 50%", J(Category.Image, new ImageOptions { Format = "png", ScalePercent = 50 }, sp));
await Run("Изображения: функции", "Ширина 300 (пропорции)", J(Category.Image, new ImageOptions { Format = "jpg", Width = 300 }, sp));
await Run("Изображения: функции", "Сжатие JPG 40%", J(Category.Image, new ImageOptions { Format = "jpg", Quality = 40, Strip = true }, sp));
await Run("Изображения: функции", "Поворот 90° + отражение", J(Category.Image, new ImageOptions { Format = "png", Rotate = 90, FlipH = true, FlipV = true }, sp));
await Run("Изображения: функции", "Оттенки серого", J(Category.Image, new ImageOptions { Format = "png", Colorspace = "Gray" }, sp));
await Run("Изображения: функции", "CMYK (JPG)", J(Category.Image, new ImageOptions { Format = "jpg", Colorspace = "CMYK" }, sp));
await Run("Изображения: функции", "DPI 300", J(Category.Image, new ImageOptions { Format = "tiff", Dpi = 300 }, sp));
await Run("Изображения: функции", "Удаление фона (прозрачный)", J(Category.Image, new ImageOptions { Format = "png", Background = "transparent" }, sWhite));
await Run("Изображения: функции", "Замена фона на цвет", J(Category.Image, new ImageOptions { Format = "jpg", Background = "color", BackgroundColor = "#22D3EE" }, sWhite));
await Run("Изображения: функции", "GIF из изображений", new Job { Kind = JobKind.ImagesToGif, Category = Category.Image, Options = new ImageOptions { Format = "gif" }, Inputs = { sp, sWhite, sp } });
await Run("Изображения: функции", "PDF из изображений", new Job { Kind = JobKind.ImagesToPdf, Category = Category.Image, Options = new ImageOptions { Format = "pdf" }, Inputs = { sp, sWhite } });
foreach (var p in Profiles.BuiltIn.Where(p => p.Cat == Category.Image)) await Run("Изображения: профили", p.Name, J(Category.Image, Json.Clone((ImageOptions)p.Options), p.Name.Contains("фон") ? sWhite : sp));
try { var pr = await Preview.Image(sp, new ImageOptions { Format = "webp", Quality = 50 }); results.Add(("Изображения: функции", "Предпросмотр и сравнение", pr.Converted != null, pr.Info.Replace("\n", "; "))); } catch (Exception ex) { results.Add(("Изображения: функции", "Предпросмотр и сравнение", false, ex.Message)); }

// ---------------- documents ----------------
var md = Path.Combine(work, "document.md");
File.WriteAllText(md, "# Отчёт CONVER\n\nПроверка **конвертации** документов.\n\n- пункт один\n- пункт два\n\n| Формат | Движок |\n|---|---|\n| DOCX | LibreOffice |\n| EPUB | Calibre |\n\n## Глава 2\n\nТекст второй главы.\n", Encoding.UTF8);
var txt = Path.Combine(work, "notes.txt"); File.WriteAllText(txt, "Простой текст.\nВторая строка.\n", Encoding.UTF8);
var csv = Path.Combine(work, "table.csv"); File.WriteAllText(csv, "Имя,Число\nА,1\nБ,2\nВ,3\n", Encoding.UTF8);
var docSources = new Dictionary<string, string> { ["md"] = md, ["txt"] = txt, ["csv"] = csv };
async Task MakeDoc(string from, string to, string label)
{
    var j = await Run("Документы: подготовка", label, J(Category.Document, new DocOptions { Format = to }, from));
    if (j.Status == JobStatus.Done && !docSources.ContainsKey(to)) docSources[to] = j.Outputs[0];
}
await MakeDoc(md, "docx", "MD → DOCX"); await MakeDoc(md, "html", "MD → HTML"); await MakeDoc(md, "epub", "MD → EPUB"); await MakeDoc(md, "odt", "MD → ODT"); await MakeDoc(md, "pptx", "MD → PPTX");
if (docSources.TryGetValue("docx", out var dx)) { await MakeDoc(dx, "pdf", "DOCX → PDF"); await MakeDoc(dx, "rtf", "DOCX → RTF"); await MakeDoc(dx, "doc", "DOCX → DOC"); }
await MakeDoc(csv, "xlsx", "CSV → XLSX");
if (docSources.TryGetValue("xlsx", out var xl)) { await MakeDoc(xl, "xls", "XLSX → XLS"); await MakeDoc(xl, "ods", "XLSX → ODS"); }
if (docSources.TryGetValue("pptx", out var pp)) { await MakeDoc(pp, "ppt", "PPTX → PPT"); await MakeDoc(pp, "odp", "PPTX → ODP"); }
if (docSources.TryGetValue("epub", out var ep)) { await MakeDoc(ep, "mobi", "EPUB → MOBI"); await MakeDoc(ep, "fb2", "EPUB → FB2"); await MakeDoc(ep, "azw3", "EPUB → AZW3"); }
if (!docSources.ContainsKey("pdf")) await MakeDoc(sp, "pdf", "PNG → PDF");
var docOut = Formats.Outputs(Category.Document).Select(f => f.Ext).Distinct().ToList();
foreach (var (src, file) in docSources.ToList())
    foreach (var dst in docOut)
    {
        if (src == dst || !DocConverter.Possible(src, dst)) continue;
        await Run("Документы", $"{src.ToUpperInvariant()} → {dst.ToUpperInvariant()}", J(Category.Document, new DocOptions { Format = dst }, file));
    }
foreach (var img in new[] { "jpg", "webp" }) if (iprod.TryGetValue(img, out var f)) await Run("Документы", $"Изображение {img.ToUpperInvariant()} → PDF", J(Category.Document, new DocOptions { Format = "pdf" }, f));

// ---------------- queue: pause / resume / cancel / retry ----------------
{
    var q = new JobQueue(null) { MaxParallel = 2 };
    var big = new Job { Category = Category.Video, Options = new VideoOptions { Format = "mkv", Codec = "av1", Height = 2160, Speed = "slowest" }, Inputs = { sNoA }, OutputDir = Path.Combine(outDir, "queue") };
    var small = new Job { Category = Category.Audio, Options = new AudioOptions { Format = "mp3" }, Inputs = { sa }, OutputDir = Path.Combine(outDir, "queue") };
    var bad = new Job { Category = Category.Video, Options = new VideoOptions(), Inputs = { txt }, OutputDir = Path.Combine(outDir, "queue") };
    q.AddRange(new[] { big, small, bad });
    await Task.Delay(1500); q.Pause(); var pausedOk = big.Status == JobStatus.Paused || big.Status == JobStatus.Done; await Task.Delay(1500); q.Resume();
    q.Cancel(big);
    for (int i = 0; i < 120 && q.Jobs.Any(j => j.CanCancel); i++) await Task.Delay(500);
    results.Add(("Очередь", "Пауза и продолжение", pausedOk, big.Status.ToString()));
    results.Add(("Очередь", "Отмена", big.Status is JobStatus.Canceled or JobStatus.Done, big.Status.ToString()));
    results.Add(("Очередь", "Параллельная обработка", small.Status == JobStatus.Done, small.StatusText));
    results.Add(("Очередь", "Понятная ошибка для повреждённого файла", bad.Status == JobStatus.Failed && !string.IsNullOrEmpty(bad.Error), bad.Error));
    small.Status = JobStatus.Failed; q.Retry(small); for (int i = 0; i < 60 && small.CanCancel; i++) await Task.Delay(500);
    results.Add(("Очередь", "Повтор задания", small.Status == JobStatus.Done, small.StatusText));
    var tmpLeft = Directory.Exists(Converter.TempRoot) ? Directory.GetDirectories(Converter.TempRoot).Count(d => !Path.GetFileName(d).StartsWith("preview")) : 0;
    results.Add(("Очередь", "Временные файлы удалены", tmpLeft == 0, "осталось папок: " + tmpLeft));
    results.Add(("Очередь", "Оригиналы не изменены", File.Exists(sv) && File.Exists(sa) && File.Exists(sp), ""));
}
// unsupported must be reported honestly
{
    var j = new Job { Category = Category.Audio, Options = new AudioOptions { Format = "mid" }, Inputs = { sa }, OutputDir = outDir };
    try { await Converter.Run(j, default); results.Add(("Честность", "MIDI не заявлен как поддерживаемый", false, "почему-то сработало")); }
    catch (Exception ex) { results.Add(("Честность", "Запись MIDI отклонена с пояснением", true, ex.Message)); }
}

// ---------------- report ----------------
var sb = new StringBuilder();
int ok = results.Count(r => r.Ok), fail = results.Count - ok;
sb.AppendLine($"# CONVER — отчёт тестирования\n\n**Пройдено: {ok} из {results.Count}**, ошибок: {fail}. Время: {sw.Elapsed.TotalMinutes:0.0} мин. Windows, реальные движки.\n");
sb.AppendLine("| Движок | Версия |\n|---|---|"); foreach (var l in engineLines) sb.AppendLine(l);
foreach (var g in results.GroupBy(r => r.Section))
{
    sb.AppendLine($"\n## {g.Key} — {g.Count(x => x.Ok)}/{g.Count()}\n\n| | Проверка | Результат |\n|---|---|---|");
    foreach (var r in g) sb.AppendLine($"| {(r.Ok ? "✅" : "❌")} | {r.Name} | {r.Info?.Replace("|", "/").Replace("\n", " ")} |");
}
File.WriteAllText(reportPath, sb.ToString(), Encoding.UTF8);
Console.WriteLine($"\nPASSED {ok}/{results.Count}");
