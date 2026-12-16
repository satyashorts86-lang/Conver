using System.Diagnostics;
using System.Windows.Input;

namespace Conver;

/// <summary>Small factory for consistent controls built from code.</summary>
public static class Ui
{
    static T R<T>(string k) => (T)Application.Current.FindResource(k);
    public static Brush Muted => R<Brush>("Muted");
    public static Brush Accent => R<Brush>("Accent");
    public static Brush Cyan => R<Brush>("Cyan");

    public static TextBlock H1(string t) => new() { Text = t, FontSize = 26, FontWeight = FontWeights.Bold };
    public static TextBlock Sub(string t) => new() { Text = t, Foreground = Muted, FontSize = 13, Margin = new Thickness(0, 2, 0, 14), TextWrapping = TextWrapping.Wrap };
    public static TextBlock Label(string t) => new() { Text = t, Foreground = Muted, FontSize = 12, Margin = new Thickness(0, 10, 0, 4) };
    public static TextBlock Note(string t) => new() { Text = t, Foreground = Muted, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };

    public static Button Btn(string text, Action click, bool accent = false, string tip = null)
    {
        var b = new Button { Content = text, Style = R<Style>(accent ? "AccentBtn" : "Btn"), ToolTip = tip };
        b.Click += (_, _) => click();
        return b;
    }
    public static Button Icon(string glyph, Action click, string tip)
    {
        var b = new Button { Content = glyph, Style = R<Style>("IconBtn"), ToolTip = tip };
        b.Click += (_, e) => { e.Handled = true; click(); };
        return b;
    }

    public static ComboBox Combo(IEnumerable<string> items, int selected, Action<int> changed)
    {
        var c = new ComboBox();
        foreach (var i in items) c.Items.Add(new ComboBoxItem { Content = i });
        c.SelectedIndex = Math.Clamp(selected, -1, c.Items.Count - 1);
        c.SelectionChanged += (_, _) => { if (c.SelectedIndex >= 0) changed(c.SelectedIndex); };
        return c;
    }
    public static TextBox Text(string value, Action<string> changed, string tip = null)
    {
        var t = new TextBox { Text = value ?? "", ToolTip = tip };
        t.TextChanged += (_, _) => changed(t.Text);
        return t;
    }
    public static CheckBox Check(string text, bool value, Action<bool> changed, string tip = null)
    {
        var c = new CheckBox { Content = text, IsChecked = value, ToolTip = tip };
        c.Click += (_, _) => changed(c.IsChecked == true);
        return c;
    }
    public static (StackPanel panel, Slider slider) SliderRow(string label, double min, double max, double value, Func<double, string> fmt, Action<double> changed)
    {
        var sp = new StackPanel();
        var l = Label(label + ": " + fmt(value));
        var s = new Slider { Minimum = min, Maximum = max, Value = value, IsSnapToTickEnabled = true, TickFrequency = 1 };
        s.ValueChanged += (_, e) => { l.Text = label + ": " + fmt(e.NewValue); changed(e.NewValue); };
        sp.Children.Add(l); sp.Children.Add(s);
        return (sp, s);
    }
    public static StackPanel Row(string label, UIElement control) { var sp = new StackPanel(); sp.Children.Add(Label(label)); sp.Children.Add(control); return sp; }
    public static Grid Two(UIElement a, UIElement b)
    {
        var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) }); g.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(b, 2); g.Children.Add(a); g.Children.Add(b); return g;
    }
    public static Border Card(UIElement child, Thickness? margin = null) => new()
    {
        Background = R<Brush>("Surface"), CornerRadius = new CornerRadius(14), Padding = new Thickness(16, 12, 16, 16), Margin = margin ?? new Thickness(0, 0, 0, 12),
        BorderBrush = R<Brush>("Line"), BorderThickness = new Thickness(1), Child = child
    };
    public static TextBlock Section(string t) => new() { Text = t, FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 2) };
    public static StackPanel Hor(params UIElement[] els) { var sp = new StackPanel { Orientation = Orientation.Horizontal }; foreach (var e in els) sp.Children.Add(e); return sp; }
    public static WrapPanel Wrap(params UIElement[] els) { var sp = new WrapPanel(); foreach (var e in els) sp.Children.Add(e); return sp; }

    public static IEnumerable<string> Expand(IEnumerable<string> paths)
    {
        foreach (var p in paths)
        {
            if (Directory.Exists(p))
            {
                IEnumerable<string> files;
                try { files = Directory.EnumerateFiles(p, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 10 }).OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase).ToList(); }
                catch { continue; }
                foreach (var f in files) if (Formats.Detect(f) != null) yield return f;
            }
            else if (File.Exists(p)) yield return p;
        }
    }

    public static void Reveal(string path) { try { Process.Start("explorer.exe", $"/select,\"{path}\""); } catch { } }
    public static void Open(string path) { try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch (Exception ex) { MessageBox.Show("Не удалось открыть: " + ex.Message); } }

    public static string Filter(Category c)
    {
        var exts = Formats.All.Where(f => f.Cat == c && f.Read && f.Ext != "raw").Select(f => "*." + f.Ext).ToList();
        if (c == Category.Image) exts.AddRange(Formats.RawExt.Select(e => "*." + e));
        return $"{Formats.CategoryName(c)}|{string.Join(";", exts.Distinct())}|Все файлы|*.*";
    }
    public static string[] PickFiles(Category? c, string title = "Выберите файлы")
    {
        var d = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = title, Filter = c is Category cc ? Filter(cc) : "Все файлы|*.*" };
        return d.ShowDialog() == true ? d.FileNames : Array.Empty<string>();
    }
    public static string PickFolder(string title = "Выберите папку")
    {
        var d = new Microsoft.Win32.OpenFolderDialog { Title = title };
        return d.ShowDialog() == true ? d.FolderName : null;
    }

    public static readonly string DefaultOut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "CONVER");
}

/// <summary>A file waiting on a category page.</summary>
public class FileItem : System.ComponentModel.INotifyPropertyChanged
{
    public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
    void On(string n) => PropertyChanged?.Invoke(this, new(n));
    public string Path { get; init; }
    public string Name => System.IO.Path.GetFileName(Path);
    public long Size { get; init; }
    public string Ext => Formats.Ext(Path).ToUpperInvariant();
    string _info = "определяю…"; public string Info { get => _info; set { _info = value; On(nameof(Info)); } }
    object _custom; public object Custom { get => _custom; set { _custom = value; On(nameof(Custom)); On(nameof(CustomMark)); } }
    public string CustomMark => _custom != null ? "★ свои настройки" : "";
    public MediaInfo Media;
    public string Icon => Formats.Detect(Path) switch { Category.Video => "", Category.Audio => "", Category.Image => "", _ => "" };
}
