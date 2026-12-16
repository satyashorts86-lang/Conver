using System.Windows.Media.Imaging;


namespace Conver;

/// <summary>Preview: original vs result, with a draggable comparison curtain.</summary>
public static class PreviewWindow
{
    public static async void Show(Window owner, string path, object options)
    {
        var w = new Window { Title = "Предпросмотр — " + Path.GetFileName(path), Width = 1100, Height = 760, Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = (Brush)Application.Current.FindResource("Bg") };
        var info = new TextBlock { Text = "Готовлю пробный фрагмент с выбранными настройками…", Margin = new Thickness(16), TextWrapping = TextWrapping.Wrap, Foreground = Ui.Muted };
        var dp = new DockPanel(); DockPanel.SetDock(info, Dock.Bottom); dp.Children.Add(info);
        var stage = new Grid { Margin = new Thickness(16, 16, 16, 0) };
        dp.Children.Add(stage); w.Content = dp; w.Show();
        try
        {
            var r = options is VideoOptions vo ? await Conver.Core.Preview.Video(path, vo) : await Conver.Core.Preview.Image(path, (ImageOptions)options);
            info.Text = r.Info + "\nПотяните ползунок, чтобы сравнить: слева исходник, справа результат.";
            info.Foreground = (Brush)Application.Current.FindResource("Text");
            var a = Load(r.Original); var b = r.Converted != null ? Load(r.Converted) : null;
            var imgA = new Image { Source = a, Stretch = Stretch.Uniform }; var imgB = new Image { Source = b, Stretch = Stretch.Uniform };
            stage.Children.Add(imgB); stage.Children.Add(imgA);
            var line = new System.Windows.Shapes.Rectangle { Width = 2, Fill = (Brush)Application.Current.FindResource("Cyan"), HorizontalAlignment = HorizontalAlignment.Left };
            stage.Children.Add(line);
            var lblA = new Border { Background = new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)), CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 3, 8, 3), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8), Child = new TextBlock { Text = "Исходник" } };
            var lblB = new Border { Background = new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)), CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 3, 8, 3), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8), Child = new TextBlock { Text = "Результат" } };
            stage.Children.Add(lblA); stage.Children.Add(lblB);
            var slider = new Slider { Minimum = 0, Maximum = 1, Value = 0.5, Margin = new Thickness(16, 8, 16, 0) };
            DockPanel.SetDock(slider, Dock.Bottom); dp.Children.Insert(1, slider);
            void Clip() { var x = stage.ActualWidth * slider.Value; imgA.Clip = new RectangleGeometry(new Rect(0, 0, Math.Max(0, x), stage.ActualHeight)); line.Margin = new Thickness(x - 1, 0, 0, 0); }
            slider.ValueChanged += (_, _) => Clip(); stage.SizeChanged += (_, _) => Clip();
            stage.MouseMove += (_, e) => { if (e.LeftButton == System.Windows.Input.MouseButtonState.Pressed) slider.Value = e.GetPosition(stage).X / Math.Max(1, stage.ActualWidth); };
            Clip();
        }
        catch (Exception ex) { info.Text = "Предпросмотр не удался: " + ex.Message; info.Foreground = (Brush)Application.Current.FindResource("Bad"); ErrorLog.Log("Предпросмотр", ex); }
    }
    static BitmapImage Load(string p)
    {
        var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.UriSource = new Uri(p); b.EndInit(); b.Freeze(); return b;
    }
}

public static class ReportWindow
{
    public static async void Open(Window owner)
    {
        var box = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontFamily = new FontFamily("Consolas"), FontSize = 12, Text = "Собираю сведения…" };
        var w = new Window { Title = "Отчёт об ошибке — CONVER", Width = 720, Height = 560, Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = (Brush)Application.Current.FindResource("Bg") };
        var dp = new DockPanel { Margin = new Thickness(16) };
        var head = Ui.Note("Нажмите «Копировать» и вставьте текст в чат с разработчиком — ошибку исправят. В отчёте нет ваших файлов, только названия и сообщения об ошибках.");
        head.FontSize = 13; head.Margin = new Thickness(0, 0, 0, 10); DockPanel.SetDock(head, Dock.Top); dp.Children.Add(head);
        var copy = Ui.Btn("Копировать", () => { try { Clipboard.SetText(box.Text); MainWindow.Instance.ToastMsg("Отчёт скопирован"); } catch { } }, accent: true);
        var bar = Ui.Wrap(copy, Ui.Btn("Очистить журнал", () => { ErrorLog.Clear(); w.Close(); }), Ui.Btn("Закрыть", () => w.Close()));
        bar.HorizontalAlignment = HorizontalAlignment.Right; bar.Margin = new Thickness(0, 10, 0, 0); DockPanel.SetDock(bar, Dock.Bottom); dp.Children.Add(bar);
        dp.Children.Add(box); w.Content = dp; w.Show();
        var failed = App.Queue.Jobs.Where(j => j.Status == JobStatus.Failed).Select(j => $"✗ {j.Title} ({j.Route}): {j.Error}").ToList();
        box.Text = await ErrorLog.Report() + (failed.Count > 0 ? "\n\n--- Ошибки в текущей очереди ---\n" + string.Join("\n", failed) : "");
    }
}

public static class InputBox
{
    public static string Ask(string question, string value)
    {
        var w = new Window { Title = "CONVER", Width = 440, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = Application.Current.MainWindow, ResizeMode = ResizeMode.NoResize, Background = (Brush)Application.Current.FindResource("Surface") };
        var t = new TextBox { Text = value, Margin = new Thickness(0, 10, 0, 14) };
        string result = null;
        var ok = Ui.Btn("OK", () => { result = t.Text; w.Close(); }, accent: true); ok.IsDefault = true;
        var sp = new StackPanel { Margin = new Thickness(18) };
        sp.Children.Add(new TextBlock { Text = question, TextWrapping = TextWrapping.Wrap }); sp.Children.Add(t);
        var b = Ui.Wrap(ok, Ui.Btn("Отмена", () => w.Close())); b.HorizontalAlignment = HorizontalAlignment.Right; sp.Children.Add(b);
        w.Content = sp; w.Loaded += (_, _) => { t.Focus(); t.SelectAll(); };
        w.ShowDialog();
        return result;
    }
}
