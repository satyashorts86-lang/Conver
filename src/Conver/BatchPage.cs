using System.Windows.Markup;
using System.Windows.Threading;

namespace Conver;

/// <summary>Batch conversion: the whole queue, one output format for many files, pause/resume/cancel/retry, per-file and overall progress.</summary>
public class BatchPage : UserControl
{
    readonly ListBox _list = new() { SelectionMode = SelectionMode.Extended };
    readonly ProgressBar _overall = new() { Maximum = 1, Height = 10, Margin = new Thickness(0, 6, 0, 0) };
    readonly TextBlock _summary = new() { Foreground = Ui.Muted, FontSize = 13 };
    readonly Button _pause;
    readonly List<(Category Cat, FormatInfo F)> _targets;
    int _target;

    public BatchPage()
    {
        var root = new DockPanel();
        var head = new StackPanel(); DockPanel.SetDock(head, Dock.Top);
        head.Children.Add(Ui.H1("Массовая конвертация"));
        head.Children.Add(Ui.Sub("Добавьте сразу много файлов и папок — CONVER сам определит тип каждого. Очередь общая для всех разделов."));

        _targets = Formats.All.Where(f => f.Write && !(f.Cat == Category.Image && f.Ext == "pdf")).GroupBy(f => (f.Cat, f.Ext)).Select(g => (g.Key.Cat, g.First())).ToList();
        var combo = Ui.Combo(_targets.Select(t => $"{Formats.CategoryName(t.Cat)}: {t.F.Name}"), Math.Max(0, _targets.FindIndex(t => t.F.Ext == Store.Get("batchTarget", "mp4"))), i => { _target = i; Store.Set("batchTarget", _targets[i].F.Ext); });
        _target = combo.SelectedIndex;
        combo.Width = 300;
        var add = Ui.Card(new StackPanel
        {
            Children = {
                Ui.Section("Добавить в очередь с единым форматом"),
                Ui.Note("Файлы другого типа пропускаются (например, документы при выборе MP4). Настройки берутся из соответствующего раздела."),
                new WrapPanel { Margin = new Thickness(0, 10, 0, 0), Children = {
                    combo, new Border { Width = 10 },
                    Ui.Btn("+ Файлы", () => AddWithFormat(Ui.PickFiles(null))),
                    Ui.Btn("+ Папка", () => { var d = Ui.PickFolder(); if (d != null) AddWithFormat(Ui.Expand(new[] { d })); }) } }
            }
        });
        add.AllowDrop = true;
        add.Drop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] f) AddWithFormat(Ui.Expand(f)); e.Handled = true; };
        head.Children.Add(add);
        root.Children.Add(head);

        _pause = Ui.Btn("⏸ Пауза", TogglePause);
        var par = Ui.Combo(Enumerable.Range(1, Math.Min(16, Math.Max(2, Environment.ProcessorCount))).Select(n => $"Параллельно: {n}"), App.Queue.MaxParallel - 1, i => { App.Queue.MaxParallel = i + 1; Store.Set("parallel", i + 1); App.Queue.Pump(); });
        par.Width = 160;
        var bar = new StackPanel { Margin = new Thickness(0, 4, 0, 10) };
        bar.Children.Add(new WrapPanel { Children = { _pause, Ui.Btn("Отменить всё", () => App.Queue.CancelAll()), Ui.Btn("Повторить неудачные", () => App.Queue.RetryFailed()),
            Ui.Btn("Отменить выбранные", () => { foreach (Job j in _list.SelectedItems.Cast<Job>().ToList()) App.Queue.Cancel(j); }),
            Ui.Btn("Очистить завершённые", () => App.Queue.ClearFinished()), par } });
        bar.Children.Add(_summary); bar.Children.Add(_overall);
        DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);

        _list.ItemsSource = App.Queue.Jobs;
        _list.ItemTemplate = (DataTemplate)XamlReader.Parse(@"<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>
  <Grid><Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width='230'/></Grid.ColumnDefinitions>
    <StackPanel>
      <TextBlock Text='{Binding Title}' FontSize='13.5' Foreground='#ECEBFF' TextTrimming='CharacterEllipsis'/>
      <StackPanel Orientation='Horizontal'>
        <TextBlock Text='{Binding Route}' FontSize='11.5' Foreground='#22D3EE' FontWeight='SemiBold'/>
        <TextBlock Text='{Binding Note}' FontSize='11.5' Foreground='#9A9BB0' Margin='10,0,0,0' TextTrimming='CharacterEllipsis'/>
      </StackPanel>
    </StackPanel>
    <StackPanel Grid.Column='1' VerticalAlignment='Center'>
      <TextBlock Text='{Binding StatusText}' FontSize='11.5' Foreground='#9A9BB0' TextTrimming='CharacterEllipsis' ToolTip='{Binding StatusText}'/>
      <ProgressBar Value='{Binding Progress, Mode=OneWay}' IsIndeterminate='{Binding Busy, Mode=OneWay}' Maximum='1' Height='6' Margin='0,5,0,0'/>
    </StackPanel>
  </Grid></DataTemplate>");
        // determinate jobs should not show the indeterminate animation
        var cm = new ContextMenu();
        void MI(string t, Action<Job> a) { var m = new MenuItem { Header = t }; m.Click += (_, _) => { foreach (var j in _list.SelectedItems.Cast<Job>().ToList()) a(j); }; cm.Items.Add(m); }
        MI("Открыть результат", j => { if (j.Outputs.Count > 0) Ui.Open(j.Outputs[0]); });
        MI("Показать в папке", j => { if (j.Outputs.Count > 0) Ui.Reveal(j.Outputs[0]); else if (Directory.Exists(j.OutputDir)) Ui.Open(j.OutputDir); });
        MI("Повторить", j => App.Queue.Retry(j));
        MI("Отменить", j => App.Queue.Cancel(j));
        MI("Скопировать текст ошибки", j => { if (j.Error != null) Clipboard.SetText(j.Title + ": " + j.Error); });
        MI("Убрать из списка", j => { if (!j.CanCancel) App.Queue.Jobs.Remove(j); });
        _list.ContextMenu = cm;
        _list.MouseDoubleClick += (_, _) => { if (_list.SelectedItem is Job j && j.Outputs.Count > 0) Ui.Reveal(j.Outputs[0]); };
        var host = new Grid();
        host.Children.Add(_list);
        var empty = new TextBlock { Text = "Очередь пуста. Добавьте файлы здесь или в разделах «Видео», «Аудио», «Изображения», «Документы».", Foreground = Ui.Muted, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 420, TextAlignment = TextAlignment.Center };
        host.Children.Add(empty);
        root.Children.Add(host);
        Content = root;

        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        t.Tick += (_, _) => { empty.Visibility = App.Queue.Jobs.Count == 0 ? Visibility.Visible : Visibility.Collapsed; Update(); };
        t.Start();
    }

    void TogglePause() { if (App.Queue.Paused) App.Queue.Resume(); else App.Queue.Pause(); Update(); }

    void Update()
    {
        var q = App.Queue;
        _pause.Content = q.Paused ? "▶ Продолжить" : "⏸ Пауза";
        var n = q.Jobs.Count; var done = q.Jobs.Count(j => j.Status == JobStatus.Done); var fail = q.Jobs.Count(j => j.Status == JobStatus.Failed);
        var run = q.Jobs.Count(j => j.Status == JobStatus.Running); var wait = q.Jobs.Count(j => j.Status == JobStatus.Waiting);
        _summary.Text = n == 0 ? "" : $"Всего {n} · готово {done} · в работе {run} · ждут {wait}" + (fail > 0 ? $" · ошибок {fail}" : "") + (q.Paused ? " · ПАУЗА" : "") + $" · общий прогресс {q.Overall * 100:0}%";
        _overall.Value = q.Overall;
    }

    void AddWithFormat(IEnumerable<string> files)
    {
        if (_target < 0) return;
        var (cat, f) = _targets[_target];
        var jobs = new List<Job>(); int skipped = 0;
        var outDir = Store.Get("outDir", Ui.DefaultOut); bool beside = Store.GetBool("beside", false);
        foreach (var p in files)
        {
            var c = Formats.Detect(p);
            bool ok = c == cat || (cat == Category.Audio && c == Category.Video) || (cat == Category.Document && c == Category.Image && f.Ext == "pdf");
            if (cat == Category.Document && ok && c == Category.Document && !DocConverter.Possible(Formats.Ext(p), f.Ext)) ok = false;
            if (!ok) { skipped++; continue; }
            object opt = cat switch
            {
                Category.Video => With(Json.Read<VideoOptions>(Store.Get("opt_video")) ?? new VideoOptions(), o => { o.Format = f.Ext; if (!FfmpegConverter.CodecsFor(f.Ext).Contains(o.Codec)) o.Codec = "auto"; }),
                Category.Audio => With(Json.Read<AudioOptions>(Store.Get("opt_audio")) ?? new AudioOptions(), o => o.Format = f.Ext),
                Category.Image => With(Json.Read<ImageOptions>(Store.Get("opt_image")) ?? new ImageOptions(), o => o.Format = f.Ext),
                _ => With(Json.Read<DocOptions>(Store.Get("opt_document")) ?? new DocOptions(), o => o.Format = f.Ext)
            };
            var key = cat.ToString().ToLowerInvariant();
            jobs.Add(new Job { Category = cat, Kind = cat == Category.Audio && c == Category.Video ? JobKind.ExtractAudio : JobKind.Convert, Options = opt, Inputs = { p },
                OutputDir = beside ? Path.GetDirectoryName(p) : outDir, NamePattern = Store.Get("pattern_" + key, "{name}") });
        }
        App.Queue.AddRange(jobs);
        MainWindow.Instance.ToastMsg($"Добавлено: {jobs.Count}" + (skipped > 0 ? $", пропущено (другой тип или невозможно): {skipped}" : ""));
    }
    static T With<T>(T o, Action<T> a) { a(o); return o; }
}

public class HistoryPage : UserControl
{
    readonly ListBox _list = new();
    readonly TextBox _search;
    List<HistoryItem> _all = new();

    public HistoryPage()
    {
        var root = new DockPanel();
        var head = new StackPanel(); DockPanel.SetDock(head, Dock.Top);
        head.Children.Add(Ui.H1("История"));
        head.Children.Add(Ui.Sub("Все конвертации с результатом, размерами и временем. Двойной щелчок — показать файл."));
        _search = Ui.Text("", _ => Filter(), "Поиск по имени");
        var tools = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var btns = Ui.Wrap(Ui.Btn("Открыть", () => Act(h => Ui.Open(h.FirstOutput))), Ui.Btn("Показать в папке", () => Act(h => Ui.Reveal(h.FirstOutput))),
            Ui.Btn("Удалить запись", () => { if (_list.SelectedItem is HistoryItem h) { Store.DeleteHistory(h.Id); Reload(); } }),
            Ui.Btn("Очистить историю", () => { if (MessageBox.Show("Очистить всю историю? Файлы останутся на диске.", "CONVER", MessageBoxButton.YesNo) == MessageBoxResult.Yes) { Store.ClearHistory(); Reload(); } }));
        DockPanel.SetDock(btns, Dock.Right); tools.Children.Add(btns); _search.Margin = new Thickness(0, 0, 12, 8); tools.Children.Add(_search);
        head.Children.Add(tools);
        root.Children.Add(head);
        _list.ItemTemplate = (DataTemplate)XamlReader.Parse(@"<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>
  <StackPanel><TextBlock Text='{Binding Title}' FontSize='13.5' Foreground='#ECEBFF' TextTrimming='CharacterEllipsis'/>
  <TextBlock Text='{Binding Info}' FontSize='11.5' Foreground='#9A9BB0' TextTrimming='CharacterEllipsis'/></StackPanel></DataTemplate>");
        _list.MouseDoubleClick += (_, _) => Act(h => Ui.Reveal(h.FirstOutput));
        root.Children.Add(_list);
        Content = root;
    }
    void Act(Action<HistoryItem> a)
    {
        if (_list.SelectedItem is not HistoryItem h) return;
        if (h.FirstOutput == null || !File.Exists(h.FirstOutput)) { MessageBox.Show("Файл не найден (удалён или перемещён)", "CONVER"); return; }
        a(h);
    }
    public void Reload() { _all = Store.History(); Filter(); }
    void Filter() { var q = _search.Text.Trim(); _list.ItemsSource = q.Length == 0 ? _all : _all.Where(h => h.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList(); }
}
