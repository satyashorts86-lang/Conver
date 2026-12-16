using System.Diagnostics;

namespace Conver;

public class SettingsPage : UserControl
{
    readonly StackPanel _engines = new();
    readonly StackPanel _gpu = new();
    readonly TextBlock _selfTest = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Margin = new Thickness(0, 8, 0, 0) };

    public SettingsPage()
    {
        var sp = new StackPanel { MaxWidth = 860, HorizontalAlignment = HorizontalAlignment.Left };
        sp.Children.Add(Ui.H1("Настройки"));
        sp.Children.Add(Ui.Sub("Всё работает без интернета. Интернет нужен только чтобы установить LibreOffice или Calibre."));

        var outBox = Ui.Text(Store.Get("outDir", Ui.DefaultOut), t => Store.Set("outDir", t));
        var outRow = new DockPanel();
        var pick = Ui.Btn("Выбрать…", () => { var d = Ui.PickFolder(); if (d != null) outBox.Text = d; }); DockPanel.SetDock(pick, Dock.Right); pick.Margin = new Thickness(8, 0, 0, 0);
        outRow.Children.Add(pick); outRow.Children.Add(outBox);
        sp.Children.Add(Ui.Card(new StackPanel { Children = {
            Ui.Section("Сохранение"),
            Ui.Row("Папка для результатов по умолчанию", outRow),
            Ui.Check("Сохранять рядом с исходным файлом", Store.GetBool("beside", false), v => Store.Set("beside", v)),
            Ui.Check("Открывать папку после завершения", Store.GetBool("openFolder", false), v => Store.Set("openFolder", v)),
            Ui.Note("Оригиналы никогда не изменяются: результат сначала пишется во временную папку, проверяется и только потом переносится. Если имя занято — добавляется (2), (3)…") } }));

        var par = Ui.Combo(Enumerable.Range(1, Math.Min(16, Math.Max(2, Environment.ProcessorCount))).Select(n => n.ToString()), App.Queue.MaxParallel - 1, i => { App.Queue.MaxParallel = i + 1; Store.Set("parallel", i + 1); });
        sp.Children.Add(Ui.Card(new StackPanel { Children = {
            Ui.Section("Производительность"),
            Ui.Row("Сколько файлов конвертировать одновременно", par),
            Ui.Note($"Процессор: {Environment.ProcessorCount} потоков. Для видео 1–2 задания одновременно обычно быстрее всего, для картинок и аудио — больше."),
            Ui.Label("Аппаратное ускорение (видеокарта)"), _gpu,
            Ui.Btn("Проверить видеокарту заново", async () => { _gpu.Children.Clear(); _gpu.Children.Add(Ui.Note("Проверяю…")); await Engines.DetectGpu(true); RefreshGpu(); }) } }));

        sp.Children.Add(Ui.Card(new StackPanel { Children = { Ui.Section("Движки конвертации"), _engines,
            Ui.Wrap(Ui.Btn("Самопроверка движков", SelfTest, accent: true), Ui.Btn("Очистить временные файлы", () => { try { Directory.Delete(Converter.TempRoot, true); } catch { } MainWindow.Instance.ToastMsg("Временные файлы удалены"); })),
            _selfTest } }));

        sp.Children.Add(Ui.Card(new StackPanel { Children = {
            Ui.Section("Лицензии"),
            Ui.Note("CONVER использует только свободные программы с открытым кодом: FFmpeg (GPL v3), ImageMagick (ImageMagick License), Pandoc (GPL v2+), Poppler (GPL v2), LibreOffice (MPL 2.0, ставится отдельно), Calibre (GPL v3, ставится отдельно). Тексты лицензий — в папке программы: engines\\licenses."),
            Ui.Note($"CONVER {typeof(SettingsPage).Assembly.GetName().Version}") } }));
        Content = new ScrollViewer { Content = sp, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    public async void Refresh()
    {
        _engines.Children.Clear();
        foreach (var e in Engines.List)
        {
            var has = Engines.Has(e.Key);
            var g = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) }); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var mark = new TextBlock { Text = has ? "✓" : "✗", FontWeight = FontWeights.Bold, Foreground = (Brush)FindResource(has ? "Ok" : "Bad"), VerticalAlignment = VerticalAlignment.Center };
            var info = new StackPanel(); Grid.SetColumn(info, 1);
            info.Children.Add(new TextBlock { Text = $"{e.Name} — {e.Purpose}", FontSize = 13.5 });
            var ver = new TextBlock { Text = has ? "проверяю версию…" : (e.WingetId != null ? "не установлен — нужен для этих форматов" : "не найден — переустановите CONVER"), Foreground = Ui.Muted, FontSize = 11.5 };
            info.Children.Add(ver);
            g.Children.Add(mark); g.Children.Add(info);
            if (!has && e.WingetId != null)
            {
                var b = Ui.Btn("Установить", () => Install(e.WingetId, e.Url, e.Name), accent: true); Grid.SetColumn(b, 2); g.Children.Add(b);
            }
            else if (has) { var b = Ui.Btn("Сайт", () => Ui.Open(e.Url)); Grid.SetColumn(b, 2); g.Children.Add(b); }
            _engines.Children.Add(g);
            if (has) { var key = e.Key; _ = Task.Run(async () => { var v = await Engines.Version(key); Dispatcher.Invoke(() => ver.Text = v ?? "установлен"); }); }
        }
        RefreshGpu();
        await Task.CompletedTask;
    }

    void RefreshGpu()
    {
        _gpu.Children.Clear();
        var g = Engines.CachedGpu;
        var keys = new[] { "auto", "cpu", "NVIDIA", "Intel", "AMD" };
        _gpu.Children.Add(Ui.Note(g == null ? "Проверка ещё идёт…" : g.Count == 0 ? "Аппаратные кодировщики не найдены — используется процессор." : "Работают: " + string.Join(", ", g.Select(x => $"{x.Vendor} {x.Codec.ToUpperInvariant()} ({x.Encoder})"))));
        _gpu.Children.Add(Ui.Note("Выбор CPU/GPU — в разделе «Видео» → «Ускорение». По умолчанию «Авто»: H.264, H.265 и AV1 кодирует видеокарта, если она это умеет."));
    }

    async void Install(string wingetId, string url, string name)
    {
        if (MessageBox.Show($"Установить {name}? Понадобится интернет и права администратора. Установка идёт через winget (официальный менеджер Windows).", "CONVER", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        MainWindow.Instance.ToastMsg($"Устанавливаю {name}… это может занять несколько минут");
        try
        {
            var r = await Engines.Run("winget", new[] { "install", "--id", wingetId, "-e", "--silent", "--accept-package-agreements", "--accept-source-agreements" });
            if (r.Code == 0 || Engines.Has(name == "LibreOffice" ? "soffice" : "calibre")) { MainWindow.Instance.ToastMsg($"✓ {name} установлен"); Refresh(); return; }
            ErrorLog.Log($"winget {wingetId}: {r.Code} {DocConverter.Tail(r.Out + r.Err)}");
        }
        catch (Exception ex) { ErrorLog.Log("winget недоступен", ex); }
        if (MessageBox.Show($"Автоматически установить {name} не получилось. Открыть официальную страницу загрузки?", "CONVER", MessageBoxButton.YesNo) == MessageBoxResult.Yes) Ui.Open(url);
    }

    async void SelfTest()
    {
        _selfTest.Text = "Проверяю…";
        var dir = Path.Combine(Converter.TempRoot, "selftest"); Directory.CreateDirectory(dir);
        var lines = new List<string>();
        async Task T(string name, string exe, params string[] a)
        {
            if (exe == null) { lines.Add("✗ " + name + ": не установлен"); return; }
            var sw = Stopwatch.StartNew();
            var r = await Engines.Run(exe, a, workDir: dir);
            lines.Add((r.Code == 0 ? "✓ " : "✗ ") + name + (r.Code == 0 ? $" ({sw.Elapsed.TotalSeconds:0.0} с)" : ": " + DocConverter.Tail(r.Err)));
            _selfTest.Text = string.Join("\n", lines);
        }
        var v = Path.Combine(dir, "t.mp4"); var png = Path.Combine(dir, "t.png"); var md = Path.Combine(dir, "t.md"); File.WriteAllText(md, "# Тест\n\nПривет");
        await T("FFmpeg: видео H.264 + AAC", Engines.FFmpeg, "-y", "-f", "lavfi", "-i", "testsrc2=s=320x240:d=1", "-f", "lavfi", "-i", "sine=d=1", "-c:v", "libx264", "-c:a", "aac", "-shortest", v);
        await T("FFmpeg: H.265, AV1, VP9", Engines.FFmpeg, "-y", "-i", v, "-c:v", "libx265", "-f", "null", "-", "-c:v", "libsvtav1", "-f", "null", "-", "-c:v", "libvpx-vp9", "-f", "null", "-");
        await T("ImageMagick: PNG", Engines.Magick, "-size", "64x64", "gradient:", png);
        await T("ImageMagick: AVIF, WEBP, JP2", Engines.Magick, png, "(", "+clone", "-write", Path.Combine(dir, "t.avif"), "+delete", ")", "(", "+clone", "-write", Path.Combine(dir, "t.webp"), "+delete", ")", Path.Combine(dir, "t.jp2"));
        await T("Pandoc: Markdown → DOCX", Engines.Pandoc, md, "-o", Path.Combine(dir, "t.docx"));
        await T("Poppler", Engines.PdfToPpm, "-v");
        if (Engines.Soffice != null) await T("LibreOffice: DOCX → PDF", Engines.Soffice, "--headless", "--convert-to", "pdf", "--outdir", dir, Path.Combine(dir, "t.docx")); else lines.Add("✗ LibreOffice не установлен — Word/Excel/PowerPoint недоступны");
        if (Engines.EbookConvert != null) await T("Calibre: версия", Engines.EbookConvert, "--version"); else lines.Add("✗ Calibre не установлен — MOBI/AZW3 недоступны");
        _selfTest.Text = string.Join("\n", lines);
        try { Directory.Delete(dir, true); } catch { }
    }
}
