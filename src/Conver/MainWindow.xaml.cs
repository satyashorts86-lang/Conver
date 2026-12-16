using System.Windows.Controls.Primitives;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Conver;

public partial class MainWindow : Window
{
    public static MainWindow Instance;
    readonly Dictionary<string, FrameworkElement> _pages = new();
    readonly Dictionary<string, RadioButton> _nav = new();
    readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(3.2) };

    static readonly (string Key, string Icon, string Name)[] Items = {
        ("video", "", "Видео"), ("audio", "", "Аудио"), ("image", "", "Изображения"), ("doc", "", "Документы"),
        ("batch", "", "Массовая конвертация"), ("history", "", "История"), ("settings", "", "Настройки") };

    public MainWindow()
    {
        InitializeComponent();
        Instance = this;
        foreach (var (key, icon, name) in Items)
        {
            var rb = new RadioButton { Style = (Style)FindResource("Nav"), Tag = key };
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            var t1 = new TextBlock { Text = icon, FontFamily = (FontFamily)FindResource("Icons"), Width = 28, VerticalAlignment = VerticalAlignment.Center };
            var t2 = new TextBlock { Text = name };
            t1.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding("Foreground") { Source = rb });
            t2.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding("Foreground") { Source = rb });
            sp.Children.Add(t1); sp.Children.Add(t2); rb.Content = sp;
            rb.Checked += Nav_Checked;
            NavPanel.Children.Add(rb); _nav[key] = rb;
        }
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); Toast.Visibility = Visibility.Collapsed; };
        App.Queue.Changed += () => Dispatcher.BeginInvoke(new Action(UpdateQueueBox));
        App.Queue.Finished += j => { UpdateQueueBox(); if (App.Queue.Jobs.All(x => !x.CanCancel)) OnAllDone(); };
        var tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) }; tick.Tick += (_, _) => UpdateQueueBox(); tick.Start();
        Drop += OnDrop;
        Loaded += (_, _) =>
        {
            Go("video");
            if (App.StartupFiles.Length > 0) AddAuto(App.StartupFiles);
            _ = Engines.DetectGpu();
            if (App.TourDir != null) _ = Tour(App.TourDir);
        };
        Closing += (s, e) =>
        {
            if (App.Queue.Jobs.Any(j => j.CanCancel) && MessageBox.Show(this, "Конвертация ещё идёт. Остановить и выйти?", "CONVER", MessageBoxButton.YesNo) != MessageBoxResult.Yes) { e.Cancel = true; return; }
            App.Queue.CancelAll();
        };
    }

    async Task Tour(string dir)
    {
        Directory.CreateDirectory(dir);
        await Task.Delay(1500);
        foreach (var key in new[] { "video", "audio", "image", "doc", "batch", "history", "settings" })
        {
            Go(key); await Task.Delay(key == "settings" ? 4000 : 1500);
            Snap(Path.Combine(dir, "screen-" + key + ".png"));
        }
        Go("video"); await Task.Delay(600);
        if (_pages["video"] is CategoryPage cp && App.StartupFiles.Length > 0) { cp.ConvertForTour(); await Task.Delay(9000); Go("batch"); await Task.Delay(1500); Snap(Path.Combine(dir, "screen-batch-running.png")); }
        Application.Current.Shutdown();
    }
    void Snap(string file)
    {
        var el = (FrameworkElement)Content; el.UpdateLayout();
        var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)el.ActualWidth, (int)el.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var dv = new DrawingVisual(); using (var dc = dv.RenderOpen()) { dc.DrawRectangle((Brush)FindResource("Bg"), null, new Rect(0, 0, el.ActualWidth, el.ActualHeight)); dc.DrawRectangle(new VisualBrush(el), null, new Rect(0, 0, el.ActualWidth, el.ActualHeight)); }
        rtb.Render(dv);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
        using var fs = File.Create(file); enc.Save(fs);
    }

    public void Go(string key) { if (_nav.TryGetValue(key, out var rb)) { if (rb.IsChecked == true) Show(key); else rb.IsChecked = true; } }

    void Nav_Checked(object s, RoutedEventArgs e)
    {
        var key = (string)((FrameworkElement)s).Tag;
        if (key == "report") { ((RadioButton)s).IsChecked = false; ReportWindow.Open(this); return; }
        Show(key);
    }

    void Show(string key)
    {
        if (!_pages.TryGetValue(key, out var page))
        {
            page = key switch
            {
                "video" => new CategoryPage(Category.Video), "audio" => new CategoryPage(Category.Audio), "image" => new CategoryPage(Category.Image),
                "doc" => new CategoryPage(Category.Document), "batch" => new BatchPage(), "history" => new HistoryPage(), _ => new SettingsPage()
            };
            _pages[key] = page;
        }
        if (page is HistoryPage hp) hp.Reload();
        if (page is SettingsPage sp) sp.Refresh();
        Host.Content = page;
        // page transition
        page.Opacity = 0;
        page.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
        HostShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    public CategoryPage Page(Category c) { var key = c switch { Category.Video => "video", Category.Audio => "audio", Category.Image => "image", _ => "doc" }; Go(key); return (CategoryPage)_pages[key]; }

    void OnDrop(object s, DragEventArgs e)
    {
        if (e.Handled) return;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files) AddAuto(files);
    }

    /// <summary>Files dropped on the window: detect the type and open the matching section.</summary>
    public void AddAuto(IEnumerable<string> paths)
    {
        var files = Ui.Expand(paths).ToList();
        var groups = files.GroupBy(f => Formats.Detect(f)).Where(g => g.Key != null).ToList();
        if (groups.Count == 0) { ToastMsg("Неизвестные файлы — формат не распознан"); return; }
        if (Host.Content is CategoryPage cp && groups.Count == 1 && groups[0].Key == cp.Cat) { cp.AddFiles(groups[0]); return; }
        foreach (var g in groups) _ = Page(g.Key.Value);
        foreach (var g in groups) ((CategoryPage)_pages[g.Key.Value switch { Category.Video => "video", Category.Audio => "audio", Category.Image => "image", _ => "doc" }]).AddFiles(g);
        Page(groups.OrderByDescending(g => g.Count()).First().Key.Value);
        if (groups.Count > 1) ToastMsg("Файлы разложены по разделам: " + string.Join(", ", groups.Select(g => Formats.CategoryName(g.Key.Value) + " " + g.Count())));
    }

    public void ToastMsg(string text)
    {
        ToastText.Text = text; Toast.Visibility = Visibility.Visible;
        Toast.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
        _toastTimer.Stop(); _toastTimer.Start();
    }

    void UpdateQueueBox()
    {
        var q = App.Queue; var active = q.Jobs.Count(j => j.CanCancel);
        if (q.Jobs.Count == 0) { QueueBox.Visibility = Visibility.Collapsed; return; }
        QueueBox.Visibility = Visibility.Visible;
        var done = q.Jobs.Count(j => j.Status == JobStatus.Done); var failed = q.Jobs.Count(j => j.Status == JobStatus.Failed);
        QueueText.Text = (q.Paused ? "⏸ Пауза · " : active > 0 ? "Конвертация · " : "Готово · ") + $"{done} из {q.Jobs.Count}" + (failed > 0 ? $" · ошибок {failed}" : "");
        QueueBar.Value = q.Overall;
        TaskbarProgress(active > 0 ? q.Overall : -1);
    }
    void QueueBox_Click(object s, System.Windows.Input.MouseButtonEventArgs e) => Go("batch");

    void TaskbarProgress(double v)
    {
        TaskbarItemInfo ??= new System.Windows.Shell.TaskbarItemInfo();
        TaskbarItemInfo.ProgressState = v < 0 ? System.Windows.Shell.TaskbarItemProgressState.None : App.Queue.Paused ? System.Windows.Shell.TaskbarItemProgressState.Paused : System.Windows.Shell.TaskbarItemProgressState.Normal;
        if (v >= 0) TaskbarItemInfo.ProgressValue = v;
    }

    void OnAllDone()
    {
        var q = App.Queue; var ok = q.Jobs.Count(j => j.Status == JobStatus.Done); var bad = q.Jobs.Count(j => j.Status == JobStatus.Failed);
        System.Media.SystemSounds.Asterisk.Play();
        ToastMsg(bad == 0 ? $"✓ Готово: {ok} файлов" : $"Готово: {ok}, с ошибками: {bad} — см. «Массовая конвертация»");
        if (Store.GetBool("openFolder", false))
        {
            var last = q.Jobs.LastOrDefault(j => j.Status == JobStatus.Done && j.Outputs.Count > 0);
            if (last != null) Ui.Reveal(last.Outputs[0]);
        }
        if (!IsActive) FlashWindow();
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool FlashWindow(IntPtr h, bool invert);
    void FlashWindow() { try { FlashWindow(new System.Windows.Interop.WindowInteropHelper(this).Handle, true); } catch { } }
}
