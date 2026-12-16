using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media.Animation;

namespace Conver;

/// <summary>One page for Video / Audio / Images / Documents: files on the left, settings on the right.</summary>
public class CategoryPage : UserControl
{
    public readonly Category Cat;
    readonly ObservableCollection<FileItem> _files = new();
    object _opt;
    readonly StackPanel _settings = new();
    readonly TextBlock _estimate = new() { Foreground = Ui.Cyan, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 8) };
    readonly ListBox _list = new() { SelectionMode = SelectionMode.Extended };
    readonly TextBlock _empty;
    readonly Border _drop;
    Button _convertBtn;
    string _extractFormat = "mp3";
    bool _building;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    string Key => Cat.ToString().ToLowerInvariant();
    VideoOptions V => _opt as VideoOptions; AudioOptions A => _opt as AudioOptions; ImageOptions I => _opt as ImageOptions; DocOptions D => _opt as DocOptions;

    public CategoryPage(Category cat)
    {
        Cat = cat;
        _opt = cat switch
        {
            Category.Video => Json.Read<VideoOptions>(Store.Get("opt_video")) ?? new VideoOptions(),
            Category.Audio => Json.Read<AudioOptions>(Store.Get("opt_audio")) ?? new AudioOptions(),
            Category.Image => Json.Read<ImageOptions>(Store.Get("opt_image")) ?? new ImageOptions(),
            _ => Json.Read<DocOptions>(Store.Get("opt_document")) ?? new DocOptions()
        };
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        var head = new StackPanel();
        head.Children.Add(Ui.H1(Formats.CategoryName(cat)));
        var outs = Formats.Outputs(cat).Select(f => f.Name.Split(' ')[0]).Distinct();
        var ins = Formats.All.Count(f => f.Cat == cat && f.Read) + (cat == Category.Image ? Formats.RawExt.Length - 1 : 0);
        head.Children.Add(Ui.Sub(cat switch
        {
            Category.Video => $"FFmpeg · читает {ins}+ форматов · сохраняет в: " + string.Join(", ", outs),
            Category.Audio => $"FFmpeg · сохраняет в: " + string.Join(", ", outs) + " · APE только чтение, MIDI не поддерживается",
            Category.Image => $"ImageMagick · сохраняет в: " + string.Join(", ", outs) + " · RAW только чтение",
            _ => "LibreOffice · Pandoc · Calibre · Poppler — PDF, Word, Excel, PowerPoint, электронные книги"
        }));
        root.Children.Add(head);

        var body = new Grid(); Grid.SetRow(body, 1);
        body.ColumnDefinitions.Add(new ColumnDefinition());
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(410) });
        root.Children.Add(body);

        // ---------- left: drop zone + files ----------
        var left = new DockPanel();
        _drop = new Border
        {
            CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1.5), Padding = new Thickness(18), Margin = new Thickness(0, 0, 0, 12), AllowDrop = true,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x34, 0x6E)), Background = new SolidColorBrush(Color.FromArgb(0x14, 0x7C, 0x5C, 0xFF)), Cursor = Cursors.Hand
        };
        var dropContent = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        dropContent.Children.Add(new TextBlock { Text = "", FontFamily = (FontFamily)FindResource("Icons"), FontSize = 28, Foreground = Ui.Accent, HorizontalAlignment = HorizontalAlignment.Center });
        dropContent.Children.Add(new TextBlock { Text = "Перетащите файлы или папки сюда", FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 2), HorizontalAlignment = HorizontalAlignment.Center });
        dropContent.Children.Add(new TextBlock { Text = "или нажмите, чтобы выбрать в проводнике", Foreground = Ui.Muted, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center });
        _drop.Child = dropContent;
        _drop.MouseLeftButtonUp += (_, _) => AddFiles(Ui.PickFiles(cat));
        _drop.DragEnter += (_, e) => Glow(true); _drop.DragLeave += (_, e) => Glow(false);
        _drop.Drop += (_, e) => { Glow(false); if (e.Data.GetData(DataFormats.FileDrop) is string[] f) AddFiles(Ui.Expand(f)); e.Handled = true; };
        DockPanel.SetDock(_drop, Dock.Top); left.Children.Add(_drop);

        var tools = Ui.Wrap(
            Ui.Btn("+ Файлы", () => AddFiles(Ui.PickFiles(cat))),
            Ui.Btn("+ Папка", () => { var d = Ui.PickFolder(); if (d != null) AddFiles(Ui.Expand(new[] { d })); }),
            Ui.Btn("Убрать выбранные", RemoveSelected),
            Ui.Btn("Очистить", () => _files.Clear()));
        DockPanel.SetDock(tools, Dock.Top); left.Children.Add(tools);

        _list.ItemsSource = _files;
        _list.ItemTemplate = (DataTemplate)XamlReader.Parse(@"<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>
  <Grid><Grid.ColumnDefinitions><ColumnDefinition Width='34'/><ColumnDefinition/><ColumnDefinition Width='Auto'/></Grid.ColumnDefinitions>
    <TextBlock Text='{Binding Icon}' FontFamily='Segoe Fluent Icons, Segoe MDL2 Assets' FontSize='18' Foreground='#7C5CFF' VerticalAlignment='Center'/>
    <StackPanel Grid.Column='1'>
      <TextBlock Text='{Binding Name}' FontSize='13.5' Foreground='#ECEBFF' TextTrimming='CharacterEllipsis'/>
      <StackPanel Orientation='Horizontal'>
        <TextBlock Text='{Binding Info}' FontSize='11.5' Foreground='#9A9BB0' TextTrimming='CharacterEllipsis'/>
        <TextBlock Text='{Binding CustomMark}' FontSize='11.5' Foreground='#22D3EE' Margin='8,0,0,0'/>
      </StackPanel>
    </StackPanel>
    <TextBlock Grid.Column='2' Text='{Binding Ext}' FontSize='11' FontWeight='Bold' Foreground='#9A9BB0' VerticalAlignment='Center' Margin='8,0,0,0'/>
  </Grid></DataTemplate>");
        _list.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Delete) RemoveSelected(); };
        _list.MouseDoubleClick += (_, _) => { if (_list.SelectedItem is FileItem f) Ui.Open(f.Path); };
        var cm = new ContextMenu();
        void MI(string t, Action a) { var m = new MenuItem { Header = t }; m.Click += (_, _) => a(); cm.Items.Add(m); }
        MI("Задать текущие настройки только выбранным", () => { foreach (FileItem f in _list.SelectedItems) f.Custom = CloneOpt(); UpdateEstimate(); MainWindow.Instance.ToastMsg("Свои настройки сохранены для выбранных файлов"); });
        MI("Сбросить свои настройки", () => { foreach (FileItem f in _list.SelectedItems) f.Custom = null; UpdateEstimate(); });
        if (cat is Category.Video or Category.Image) MI("Предпросмотр", Preview);
        MI("Открыть", () => { if (_list.SelectedItem is FileItem f) Ui.Open(f.Path); });
        MI("Показать в проводнике", () => { if (_list.SelectedItem is FileItem f) Ui.Reveal(f.Path); });
        MI("Убрать из списка", RemoveSelected);
        _list.ContextMenu = cm;
        _list.SelectionChanged += (_, _) => { if (Cat == Category.Document) BuildSettings(); };
        var listHost = new Grid();
        listHost.Children.Add(_list);
        _empty = new TextBlock { Text = "Список пуст", Foreground = Ui.Muted, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        listHost.Children.Add(_empty);
        left.Children.Add(listHost);
        _files.CollectionChanged += (_, _) => { _empty.Visibility = _files.Count == 0 ? Visibility.Visible : Visibility.Collapsed; UpdateButtons(); UpdateEstimate(); };
        body.Children.Add(left);

        // ---------- right: settings + actions ----------
        var right = new DockPanel(); Grid.SetColumn(right, 2);
        var actions = BuildActions(); DockPanel.SetDock(actions, Dock.Bottom); right.Children.Add(actions);
        right.Children.Add(new ScrollViewer { Content = _settings, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 6, 0) });
        body.Children.Add(right);
        Content = root;
        BuildSettings();
        UpdateButtons();
    }

    void Glow(bool on)
    {
        var b = (SolidColorBrush)_drop.BorderBrush.CloneCurrentValue();
        b.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(on ? Color.FromRgb(0x22, 0xD3, 0xEE) : Color.FromRgb(0x3A, 0x34, 0x6E), TimeSpan.FromMilliseconds(180)));
        _drop.BorderBrush = b;
    }

    object CloneOpt() => _opt switch { VideoOptions v => Json.Clone(v), AudioOptions a => Json.Clone(a), ImageOptions i => Json.Clone(i), DocOptions d => Json.Clone(d), _ => null };

    // ---------------- files ----------------
    public void AddFiles(IEnumerable<string> paths)
    {
        int added = 0, skipped = 0;
        foreach (var p in paths)
        {
            if (_files.Any(f => string.Equals(f.Path, p, StringComparison.OrdinalIgnoreCase))) continue;
            var c = Formats.Detect(p);
            bool ok = c == Cat || (Cat == Category.Audio && c == Category.Video) || (Cat == Category.Video && Formats.Ext(p) == "gif") || (Cat == Category.Document && c == Category.Image);
            if (!ok) { skipped++; continue; }
            long size = 0; try { size = new FileInfo(p).Length; } catch { }
            var fi = new FileItem { Path = p, Size = size };
            _files.Add(fi); added++;
            _ = Describe(fi);
        }
        if (skipped > 0) MainWindow.Instance?.ToastMsg($"Пропущено {skipped}: это не {Formats.CategoryName(Cat).ToLower()} — перетащите их на окно, CONVER сам разложит по разделам");
    }

    async Task Describe(FileItem f)
    {
        try
        {
            var size = Fmt.Size(f.Size);
            if (Cat is Category.Video or Category.Audio)
            {
                f.Media = await Probe.Media(f.Path);
                f.Info = f.Media == null ? "не читается — файл повреждён?" : f.Media.Summary + " · " + size;
            }
            else if (Cat == Category.Image)
            {
                var ii = await Probe.Image(f.Path);
                f.Info = ii == null ? "не читается — формат не поддерживается или файл повреждён" : $"{ii.Width}×{ii.Height} · {ii.Format}" + (ii.Frames > 1 ? $" · кадров: {ii.Frames}" : "") + (ii.Dpi > 1 ? $" · {ii.Dpi:0} DPI" : "") + " · " + size;
            }
            else
            {
                var src = Formats.Ext(f.Path);
                var can = Formats.Outputs(Category.Document).Select(x => x.Ext).Distinct().Where(d => DocConverter.Possible(src, d)).Select(d => d.ToUpperInvariant());
                f.Info = size + " · можно в: " + string.Join(", ", can);
            }
        }
        catch (Exception ex) { f.Info = "ошибка чтения: " + ex.Message; }
        UpdateEstimate();
    }

    void RemoveSelected() { foreach (var f in _list.SelectedItems.Cast<FileItem>().ToList()) _files.Remove(f); }

    // ---------------- settings ----------------
    void Changed() { if (_building) return; UpdateEstimate(); }

    void BuildSettings()
    {
        _building = true;
        _settings.Children.Clear();
        _settings.Children.Add(ProfileCard());
        switch (Cat)
        {
            case Category.Video: VideoSettings(); break;
            case Category.Audio: AudioSettings(); break;
            case Category.Image: ImageSettings(); break;
            default: DocSettings(); break;
        }
        _building = false;
        UpdateEstimate();
    }

    void Card(string title, params UIElement[] items)
    {
        var sp = new StackPanel(); sp.Children.Add(Ui.Section(title));
        foreach (var i in items) if (i != null) sp.Children.Add(i);
        _settings.Children.Add(Ui.Card(sp));
    }

    UIElement ProfileCard()
    {
        var builtins = Profiles.BuiltIn.Where(p => p.Cat == Cat).ToList();
        var users = Store.Profiles(Cat);
        var names = new List<string> { "— выберите профиль —" };
        names.AddRange(builtins.Select(p => p.Name + (p.Hint != null ? "  ·  " + p.Hint : "")));
        names.AddRange(users.Select(u => "👤 " + u.Name));
        var combo = Ui.Combo(names, 0, i =>
        {
            if (i == 0) return;
            if (i <= builtins.Count) _opt = Cat switch { Category.Video => Json.Clone((VideoOptions)builtins[i - 1].Options), Category.Audio => Json.Clone((AudioOptions)builtins[i - 1].Options), Category.Image => Json.Clone((ImageOptions)builtins[i - 1].Options), _ => _opt };
            else
            {
                var u = users[i - 1 - builtins.Count];
                _opt = Cat switch { Category.Video => Json.Read<VideoOptions>(u.Json), Category.Audio => Json.Read<AudioOptions>(u.Json), Category.Image => Json.Read<ImageOptions>(u.Json), _ => Json.Read<DocOptions>(u.Json) };
            }
            Dispatcher.BeginInvoke(new Action(BuildSettings));
            MainWindow.Instance.ToastMsg("Профиль применён");
        });
        var save = Ui.Btn("Сохранить как профиль", () =>
        {
            var name = InputBox.Ask("Название профиля", "Мой профиль"); if (string.IsNullOrWhiteSpace(name)) return;
            Store.SaveProfile(name.Trim(), Cat, _opt); BuildSettings(); MainWindow.Instance.ToastMsg("Профиль «" + name + "» сохранён");
        });
        var del = Ui.Btn("Удалить мой профиль", () =>
        {
            if (users.Count == 0) { MainWindow.Instance.ToastMsg("Своих профилей пока нет"); return; }
            var name = InputBox.Ask("Какой профиль удалить? (" + string.Join(", ", users.Select(u => u.Name)) + ")", users[0].Name);
            if (string.IsNullOrWhiteSpace(name)) return; Store.DeleteProfile(name.Trim(), Cat); BuildSettings();
        });
        var sp = new StackPanel();
        sp.Children.Add(Ui.Section("Профиль"));
        sp.Children.Add(combo);
        var w = Ui.Wrap(save, del);
        if (Cat is Category.Video or Category.Audio)
            w.Children.Insert(0, Ui.Btn("✨ Подобрать автоматически", () =>
            {
                var mi = (_list.SelectedItem as FileItem ?? _files.FirstOrDefault())?.Media;
                if (mi == null) { MainWindow.Instance.ToastMsg("Сначала добавьте файл"); return; }
                _opt = Cat == Category.Video ? Profiles.AutoVideo(mi, V) : Profiles.AutoAudio(mi, A);
                BuildSettings(); MainWindow.Instance.ToastMsg("Настройки подобраны по исходнику: " + mi.Summary);
            }));
        w.Margin = new Thickness(0, 10, 0, 0);
        sp.Children.Add(w);
        return Ui.Card(sp);
    }

    // ---------- video ----------
    static readonly (string Name, int W, int H)[] Res = {
        ("Как в исходнике", 0, 0), ("8K — 7680×4320", 7680, 4320), ("4K — 3840×2160", 3840, 2160), ("2K — 2560×1440", 2560, 1440), ("Full HD — 1920×1080", 1920, 1080),
        ("HD — 1280×720", 1280, 720), ("SD — 854×480", 854, 480), ("360p — 640×360", 640, 360), ("Вертикально 1080×1920", 1080, 1920), ("Квадрат 1080×1080", 1080, 1080),
        ("По высоте 1080 (пропорции)", 0, 1080), ("По высоте 720 (пропорции)", 0, 720), ("Свой размер…", -1, -1) };
    void VideoSettings()
    {
        var o = V;
        var outs = Formats.Outputs(Category.Video).ToList();
        var fmt = Ui.Combo(outs.Select(f => f.Label), outs.FindIndex(f => f.Ext == o.Format), i => { o.Format = outs[i].Ext; Dispatcher.BeginInvoke(new Action(BuildSettings)); });
        bool anim = o.Format is "gif" or "apng";
        UIElement codec = null, hw = null;
        if (!anim)
        {
            var allowed = FfmpegConverter.CodecsFor(o.Format);
            var codecs = FfmpegConverter.VideoCodecs.Where(c => c.Key is "auto" or "copy" || allowed.Contains(c.Key)).ToList();
            if (!codecs.Any(c => c.Key == o.Codec)) o.Codec = "auto";
            codec = Ui.Row("Видеокодек", Ui.Combo(codecs.Select(c => c.Name), codecs.FindIndex(c => c.Key == o.Codec), i => { o.Codec = codecs[i].Key; Changed(); }));
            var hwKeys = new[] { "auto", "cpu", "NVIDIA", "Intel", "AMD" };
            var gpu = Engines.CachedGpu;
            var hwNames = new[] { "Авто (видеокарта, если есть)", "Только процессор (CPU)", "NVIDIA (NVENC)", "Intel (Quick Sync)", "AMD (AMF)" };
            hw = Ui.Row("Ускорение", new StackPanel { Children = {
                Ui.Combo(hwNames, Array.IndexOf(hwKeys, o.Hardware), i => { o.Hardware = hwKeys[i]; Changed(); }),
                Ui.Note(gpu == null ? "Проверяю видеокарту…" : gpu.Count == 0 ? "Видеокарта для кодирования не найдена — будет CPU" : "Найдено: " + string.Join(", ", gpu.Select(g => g.Vendor + " " + g.Codec.ToUpperInvariant()).Distinct()) + ". GPU быстрее, CPU — чуть лучше качество на тот же размер.") } });
        }
        Card("Формат и кодек", Ui.Row("Сохранить как", fmt), codec, hw);

        if (!anim)
        {
            var modeHost = new StackPanel();
            void BuildMode()
            {
                modeHost.Children.Clear();
                if (o.Mode == QualityMode.Quality) modeHost.Children.Add(Ui.SliderRow("Качество", 0, 100, o.Quality, v => $"{v:0} — " + (v >= 85 ? "почти без потерь" : v >= 70 ? "высокое" : v >= 50 ? "хорошее" : v >= 30 ? "среднее" : "низкое, маленький файл"), v => { o.Quality = (int)v; Changed(); }).panel);
                else if (o.Mode == QualityMode.Bitrate) modeHost.Children.Add(Ui.Row("Битрейт видео, кбит/с", Ui.Text(o.BitrateKbps.ToString(), t => { if (int.TryParse(t, out var b) && b > 0) { o.BitrateKbps = b; Changed(); } })));
                else modeHost.Children.Add(Ui.Row("Размер файла, МБ", Ui.Text(o.TargetSizeMb.ToString(Inv), t => { if (double.TryParse(t.Replace(',', '.'), NumberStyles.Float, Inv, out var m) && m > 0) { o.TargetSizeMb = m; Changed(); } })));
            }
            var seg = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            foreach (var (m, n) in new[] { (QualityMode.Quality, "Качество"), (QualityMode.Bitrate, "Битрейт"), (QualityMode.TargetSize, "Размер файла") })
            {
                var rb = new RadioButton { Content = n, Style = (Style)FindResource("Seg"), GroupName = "qm" + GetHashCode(), IsChecked = o.Mode == m };
                rb.Checked += (_, _) => { o.Mode = m; BuildMode(); Changed(); }; seg.Children.Add(rb);
            }
            BuildMode();
            var speeds = new[] { "fastest", "fast", "medium", "slow", "slowest" };
            Card("Качество и сжатие", seg, modeHost,
                Ui.Row("Скорость кодирования", Ui.Combo(new[] { "Максимально быстро", "Быстро", "Сбалансировано", "Медленно — лучше сжатие", "Очень медленно — максимум сжатия" }, Array.IndexOf(speeds, o.Speed), i => { o.Speed = speeds[i]; Changed(); })));
        }

        // resolution
        int ri = Array.FindIndex(Res, r => r.W == o.Width && r.H == o.Height); if (ri < 0) ri = Res.Length - 1;
        var custom = Ui.Two(Ui.Row("Ширина", Ui.Text(o.Width.ToString(), t => { o.Width = int.TryParse(t, out var x) ? Math.Max(0, x / 2 * 2) : 0; Changed(); })),
                            Ui.Row("Высота", Ui.Text(o.Height.ToString(), t => { o.Height = int.TryParse(t, out var x) ? Math.Max(0, x / 2 * 2) : 0; Changed(); })));
        custom.Visibility = ri == Res.Length - 1 ? Visibility.Visible : Visibility.Collapsed;
        var res = Ui.Combo(Res.Select(r => r.Name), ri, i => { if (Res[i].W >= 0) { o.Width = Res[i].W; o.Height = Res[i].H; custom.Visibility = Visibility.Collapsed; } else custom.Visibility = Visibility.Visible; Changed(); });
        var fpsList = new double[] { 0, 12, 15, 23.976, 24, 25, 29.97, 30, 48, 50, 60, 120 };
        var fps = Ui.Combo(fpsList.Select(f => f == 0 ? "Как в исходнике" : f.ToString("0.###", Inv) + " fps"), Math.Max(0, Array.IndexOf(fpsList, o.Fps)), i => { o.Fps = fpsList[i]; Changed(); });
        var aspects = new[] { "keep", "16:9", "4:3", "1:1", "9:16", "4:5", "21:9", "2.35:1" };
        var asp = Ui.Combo(new[] { "Как в исходнике", "16:9", "4:3", "1:1 (квадрат)", "9:16 (вертикально)", "4:5", "21:9", "2.35:1 (кино)" }, Math.Max(0, Array.IndexOf(aspects, o.Aspect)), i => { o.Aspect = aspects[i]; Changed(); });
        var fit = Ui.Combo(new[] { "Чёрные поля", "Обрезать края", "Растянуть" }, (int)o.AspectFit, i => { o.AspectFit = (AspectMode)i; Changed(); });
        Card("Размер кадра", Ui.Row("Разрешение", res), custom, Ui.Row("Частота кадров (FPS)", fps), Ui.Two(Ui.Row("Соотношение сторон", asp), Ui.Row("Как подогнать", fit)),
            Ui.Note("Увеличение до 4K/8K растягивает кадр (lanczos); деталей больше не станет, но видео подойдёт для площадок с требованием 4K."));

        Card("Обрезка и части",
            Ui.Two(Ui.Row("Начало (ч:мм:сс)", Ui.Text(o.TrimStart > 0 ? Fmt.Time(o.TrimStart) : "", t => { o.TrimStart = Fmt.ParseTime(t); Changed(); }, "Пусто — с начала")),
                   Ui.Row("Конец (ч:мм:сс)", Ui.Text(o.TrimEnd > 0 ? Fmt.Time(o.TrimEnd) : "", t => { o.TrimEnd = Fmt.ParseTime(t); Changed(); }, "Пусто — до конца"))),
            Ui.Row("Разделить на части по, минут (0 — не делить)", Ui.Text(o.SplitMinutes > 0 ? o.SplitMinutes.ToString(Inv) : "0", t => { o.SplitMinutes = double.TryParse(t.Replace(',', '.'), NumberStyles.Float, Inv, out var m) ? Math.Max(0, m) : 0; Changed(); })));

        var rots = new[] { 0, 90, 180, 270 };
        Card("Поворот и отражение",
            Ui.Combo(new[] { "Без поворота", "90° по часовой", "180°", "90° против часовой" }, Array.IndexOf(rots, o.Rotate), i => { o.Rotate = rots[i]; Changed(); }),
            Ui.Hor(Ui.Check("Отразить по горизонтали", o.FlipH, v => { o.FlipH = v; Changed(); }), new Border { Width = 16 }, Ui.Check("По вертикали", o.FlipV, v => { o.FlipV = v; Changed(); })));

        if (!anim)
        {
            var audios = new[] { "auto", "copy", "remove", "aac", "mp3", "opus", "ac3", "flac", "pcm_s16le" };
            var abr = new[] { 64, 96, 128, 160, 192, 256, 320 };
            var extract = new[] { "mp3", "m4a", "aac", "flac", "wav", "ogg", "opus" };
            Card("Звук",
                Ui.Row("Звуковая дорожка", Ui.Combo(new[] { "Авто (лучший для формата)", "Без перекодирования", "Удалить звук", "AAC", "MP3", "Opus", "AC3", "FLAC", "PCM (без сжатия)" }, Math.Max(0, Array.IndexOf(audios, o.Audio)), i => { o.Audio = audios[i]; Changed(); })),
                Ui.Row("Битрейт звука", Ui.Combo(abr.Select(b => b + " кбит/с"), Math.Max(0, Array.IndexOf(abr, o.AudioBitrate)), i => { o.AudioBitrate = abr[i]; Changed(); })),
                Ui.Check("Нормализовать громкость (EBU R128)", o.Normalize, v => { o.Normalize = v; Changed(); }),
                Ui.Row("Формат для «Извлечь звук»", Ui.Combo(extract.Select(e => e.ToUpperInvariant()), Array.IndexOf(extract, _extractFormat), i => _extractFormat = extract[i])));
        }

        var pos = new[] { "br", "bl", "tr", "tl", "c" };
        var imgBox = Ui.Text(o.WatermarkImage, t => { o.WatermarkImage = t; Changed(); }, "Путь к PNG с прозрачностью");
        Card("Водяной знак",
            Ui.Row("Текст", Ui.Text(o.WatermarkText, t => { o.WatermarkText = t; Changed(); })),
            Ui.Row("Или картинка (логотип)", new DockPanel { Children = { DockRight(Ui.Btn("…", () => { var f = Ui.PickFiles(Category.Image, "Логотип"); if (f.Length > 0) imgBox.Text = f[0]; })), imgBox } }),
            Ui.Row("Положение", Ui.Combo(new[] { "Справа внизу", "Слева внизу", "Справа вверху", "Слева вверху", "По центру" }, Math.Max(0, Array.IndexOf(pos, o.WatermarkPos)), i => { o.WatermarkPos = pos[i]; Changed(); })),
            Ui.SliderRow("Прозрачность", 10, 100, o.WatermarkOpacity, v => $"{v:0}%", v => o.WatermarkOpacity = (int)v).panel,
            Ui.SliderRow("Размер", 1, 20, o.WatermarkSize, v => $"{v:0}", v => o.WatermarkSize = (int)v).panel);

        if (!anim) Card("Производительность", ThreadsRow(o.Threads, t => o.Threads = t));
    }
    static UIElement DockRight(UIElement e) { DockPanel.SetDock(e, Dock.Right); if (e is FrameworkElement fe) fe.Margin = new Thickness(6, 0, 0, 0); return e; }

    UIElement ThreadsRow(int value, Action<int> set)
    {
        var list = new List<int> { 0 }; for (int i = 1; i <= Environment.ProcessorCount; i *= 2) list.Add(i); if (!list.Contains(Environment.ProcessorCount)) list.Add(Environment.ProcessorCount);
        return Ui.Row("Потоков процессора", Ui.Combo(list.Select(x => x == 0 ? $"Авто (все {Environment.ProcessorCount})" : x.ToString()), Math.Max(0, list.IndexOf(value)), i => { set(list[i]); Changed(); }));
    }

    // ---------- audio ----------
    void AudioSettings()
    {
        var o = A;
        var outs = Formats.Outputs(Category.Audio).ToList();
        var af = FfmpegConverter.AudioFormats.TryGetValue(o.Format, out var x) ? x : null;
        var fmt = Ui.Combo(outs.Select(f => f.Label), outs.FindIndex(f => f.Ext == o.Format), i => { o.Format = outs[i].Ext; Dispatcher.BeginInvoke(new Action(BuildSettings)); });
        var notSupported = Formats.All.Where(f => f.Cat == Category.Audio && !f.Write).Select(f => $"{f.Name}: {f.Note}");
        Card("Формат", Ui.Row("Сохранить как", fmt), Ui.Note(string.Join("\n", notSupported)));
        var brs = new[] { 32, 48, 64, 96, 128, 160, 192, 224, 256, 320 };
        var srs = new[] { 0, 8000, 11025, 16000, 22050, 32000, 44100, 48000, 88200, 96000 };
        var chs = new[] { 0, 1, 2 };
        var bds = new[] { 0, 16, 24 };
        var items = new List<UIElement>();
        if (af != null && !af.Lossless && o.Format != "amr")
            items.Add(Ui.Row("Битрейт", Ui.Combo(brs.Select(b => b + " кбит/с" + (b >= 256 ? " — максимум" : b >= 192 ? " — высокое" : b >= 128 ? " — хорошее" : " — речь")), Math.Max(0, Array.IndexOf(brs, o.Bitrate)), i => { o.Bitrate = brs[i]; Changed(); })));
        if (af?.Lossless == true) items.Add(Ui.Note("Формат без потерь: битрейт подбирается сам, качество сохраняется 1:1."));
        if (af?.Lossless == true && o.Format is "wav" or "aiff" or "flac" or "alac" or "wv")
            items.Add(Ui.Row("Разрядность", Ui.Combo(new[] { "Авто (как в исходнике)", "16 бит (CD)", "24 бит (студия)" }, Math.Max(0, Array.IndexOf(bds, o.BitDepth)), i => { o.BitDepth = bds[i]; Changed(); })));
        if (o.Format != "amr")
        {
            items.Add(Ui.Row("Частота дискретизации", Ui.Combo(srs.Select(s => s == 0 ? "Как в исходнике" : (s / 1000.0).ToString("0.###", Inv) + " кГц"), Math.Max(0, Array.IndexOf(srs, o.SampleRate)), i => { o.SampleRate = srs[i]; Changed(); })));
            items.Add(Ui.Row("Каналы", Ui.Combo(new[] { "Как в исходнике", "Моно", "Стерео" }, Math.Max(0, Array.IndexOf(chs, o.Channels)), i => { o.Channels = chs[i]; Changed(); })));
        }
        else items.Add(Ui.Note("AMR всегда 8 кГц, моно, 12.2 кбит/с — формат для голоса."));
        items.Add(Ui.Check("Нормализовать громкость (EBU R128, −16 LUFS)", o.Normalize, v => { o.Normalize = v; Changed(); }));
        items.Add(Ui.Check("Без перекодирования, если формат уже такой же", o.CopyIfPossible, v => { o.CopyIfPossible = v; Changed(); }, "Например, AAC из MP4 → M4A сохраняется 1:1"));
        Card("Качество", items.ToArray());
        Card("Обрезка",
            Ui.Two(Ui.Row("Начало (ч:мм:сс)", Ui.Text(o.TrimStart > 0 ? Fmt.Time(o.TrimStart) : "", t => { o.TrimStart = Fmt.ParseTime(t); Changed(); })),
                   Ui.Row("Конец (ч:мм:сс)", Ui.Text(o.TrimEnd > 0 ? Fmt.Time(o.TrimEnd) : "", t => { o.TrimEnd = Fmt.ParseTime(t); Changed(); }))));
        Card("Производительность", ThreadsRow(o.Threads, t => o.Threads = t));
    }

    // ---------- image ----------
    void ImageSettings()
    {
        var o = I;
        var outs = Formats.Outputs(Category.Image).Where(f => f.Ext != "pdf").ToList();
        var fmt = Ui.Combo(outs.Select(f => f.Label), outs.FindIndex(f => f.Ext == o.Format), i => { o.Format = outs[i].Ext; Dispatcher.BeginInvoke(new Action(BuildSettings)); });
        bool lossy = o.Format is "jpg" or "jpeg" or "webp" or "heic" or "heif" or "avif" or "jp2";
        Card("Формат и качество", Ui.Row("Сохранить как", fmt),
            lossy ? Ui.SliderRow("Качество", 1, 100, o.Quality, v => $"{v:0}%" + (v >= 90 ? " — максимум" : v >= 75 ? " — высокое" : v >= 50 ? " — сжатие" : " — сильное сжатие"), v => { o.Quality = (int)v; Changed(); }).panel : Ui.Note("Формат без потерь — качество не меняется."),
            Ui.Check("Удалить метаданные (EXIF, геотеги) — меньше размер", o.Strip, v => { o.Strip = v; Changed(); }));
        int mode = o.ScalePercent > 0 ? 1 : (o.Width > 0 || o.Height > 0) ? 2 : 0;
        var host = new StackPanel();
        void BuildSize()
        {
            host.Children.Clear();
            if (mode == 1) host.Children.Add(Ui.SliderRow("Масштаб", 5, 400, o.ScalePercent > 0 ? o.ScalePercent : 50, v => $"{v:0}%", v => { o.ScalePercent = (int)v; Changed(); }).panel);
            if (mode == 2)
            {
                host.Children.Add(Ui.Two(Ui.Row("Ширина, px", Ui.Text(o.Width > 0 ? o.Width.ToString() : "", t => { o.Width = int.TryParse(t, out var x) ? x : 0; Changed(); })),
                                         Ui.Row("Высота, px", Ui.Text(o.Height > 0 ? o.Height.ToString() : "", t => { o.Height = int.TryParse(t, out var x) ? x : 0; Changed(); }))));
                host.Children.Add(Ui.Check("Сохранять пропорции", o.KeepAspect, v => { o.KeepAspect = v; Changed(); }));
            }
        }
        BuildSize();
        Card("Размер", Ui.Combo(new[] { "Без изменения", "В процентах", "В пикселях" }, mode, i => { mode = i; if (i != 1) o.ScalePercent = 0; if (i != 2) { o.Width = 0; o.Height = 0; } if (i == 1 && o.ScalePercent == 0) o.ScalePercent = 50; BuildSize(); Changed(); }), host);
        var rots = new[] { 0, 90, 180, 270 };
        Card("Поворот и отражение", Ui.Combo(new[] { "Без поворота", "90° по часовой", "180°", "90° против часовой" }, Array.IndexOf(rots, o.Rotate), i => { o.Rotate = rots[i]; Changed(); }),
            Ui.Hor(Ui.Check("Отразить по горизонтали", o.FlipH, v => { o.FlipH = v; Changed(); }), new Border { Width = 16 }, Ui.Check("По вертикали", o.FlipV, v => { o.FlipV = v; Changed(); })));
        var cs = new[] { "keep", "sRGB", "CMYK", "Gray" };
        var icc = Ui.Text(o.IccProfile, t => { o.IccProfile = t; Changed(); }, "Файл .icc / .icm");
        Card("Цвет и печать",
            Ui.Row("Цветовая модель", Ui.Combo(new[] { "Как в исходнике", "sRGB (экран)", "CMYK (печать)", "Оттенки серого" }, Math.Max(0, Array.IndexOf(cs, o.Colorspace)), i => { o.Colorspace = cs[i]; Changed(); })),
            Ui.Row("ICC-профиль (необязательно)", new DockPanel { Children = { DockRight(Ui.Btn("…", () => { var d = new Microsoft.Win32.OpenFileDialog { Filter = "ICC|*.icc;*.icm" }; if (d.ShowDialog() == true) icc.Text = d.FileName; })), icc } }),
            Ui.Row("DPI (0 — как в исходнике)", Ui.Text(o.Dpi.ToString(), t => { o.Dpi = int.TryParse(t, out var x) ? Math.Max(0, x) : 0; Changed(); })));
        var bgs = new[] { "keep", "transparent", "color" };
        Card("Фон",
            Ui.Combo(new[] { "Оставить как есть", "Удалить однотонный фон (прозрачный)", "Заменить однотонный фон цветом" }, Math.Max(0, Array.IndexOf(bgs, o.Background)), i => { o.Background = bgs[i]; Changed(); }),
            Ui.Row("Цвет нового фона", Ui.Text(o.BackgroundColor, t => { o.BackgroundColor = t; Changed(); }, "#FFFFFF или white")),
            Ui.SliderRow("Чувствительность", 0, 50, o.BackgroundFuzz, v => $"{v:0}%", v => o.BackgroundFuzz = (int)v).panel,
            Ui.Note("Фон определяется по углам картинки (однотонный фон: студийное фото, скриншот, логотип). Для прозрачности сохраняйте в PNG, WEBP, TIFF, AVIF."));
        Card("GIF из изображений", Ui.SliderRow("Задержка кадра", 20, 2000, o.GifDelay, v => $"{v:0} мс", v => o.GifDelay = (int)v).panel);
        Card("Производительность", ThreadsRow(o.Threads, t => o.Threads = t));
    }

    // ---------- documents ----------
    void DocSettings()
    {
        var o = D;
        var outs = Formats.Outputs(Category.Document).GroupBy(f => f.Ext).Select(g => g.First()).ToList();
        var sel = _list.SelectedItems.Cast<FileItem>().ToList(); if (sel.Count == 0) sel = _files.ToList();
        var srcs = sel.Select(f => Formats.Ext(f.Path)).Distinct().ToList();
        var combo = new ComboBox();
        foreach (var f in outs)
        {
            bool ok = srcs.Count == 0 || srcs.All(s => DocConverter.Possible(s == "htm" ? "html" : s, f.Ext));
            combo.Items.Add(new ComboBoxItem { Content = f.Label + (ok ? "" : "  — не для этих файлов"), IsEnabled = ok });
        }
        combo.SelectedIndex = outs.FindIndex(f => f.Ext == o.Format);
        combo.SelectionChanged += (_, _) => { if (combo.SelectedIndex >= 0) { o.Format = outs[combo.SelectedIndex].Ext; Dispatcher.BeginInvoke(new Action(BuildSettings)); } };
        var hints = new List<UIElement> { Ui.Row("Сохранить как", combo) };
        foreach (var s in srcs.Take(6))
        {
            var plan = DocConverter.Choose(s, o.Format, out var missing);
            hints.Add(Ui.Note(plan != null ? $"{s.ToUpperInvariant()} → {o.Format.ToUpperInvariant()}: " + string.Join(" → ", plan.Select(p => EngineName(p.Engine)))
                : missing != null ? $"{s.ToUpperInvariant()} → {o.Format.ToUpperInvariant()}: нужен {missing} (Настройки → Движки)" : $"{s.ToUpperInvariant()} → {o.Format.ToUpperInvariant()}: невозможно"));
        }
        Card("Формат", hints.ToArray());
        if (o.Format is "png" or "jpg")
            Card("Страницы в изображения", Ui.SliderRow("Разрешение", 72, 600, o.ImageDpi, v => $"{v:0} DPI", v => o.ImageDpi = (int)v).panel);
        var status = new StackPanel();
        foreach (var e in Engines.List.Where(x => x.Key is "soffice" or "pandoc" or "calibre" or "poppler"))
        {
            bool has = Engines.Has(e.Key);
            var row = Ui.Hor(new TextBlock { Text = has ? "✓" : "✗", Foreground = has ? (Brush)FindResource("Ok") : (Brush)FindResource("Bad"), Width = 18, FontWeight = FontWeights.Bold },
                new TextBlock { Text = $"{e.Name} — {e.Purpose}", Foreground = has ? (Brush)FindResource("Text") : Ui.Muted, TextWrapping = TextWrapping.Wrap, MaxWidth = 300 });
            row.Margin = new Thickness(0, 4, 0, 0); status.Children.Add(row);
        }
        if (!Engines.Has("soffice") || !Engines.Has("calibre")) status.Children.Add(Ui.Btn("Установить недостающие…", () => MainWindow.Instance.Go("settings")));
        Card("Движки", status, Ui.Note("Структура, таблицы, картинки и оформление сохраняются настолько, насколько позволяет исходный файл. PDF → Word восстанавливает текст и картинки, но сложная вёрстка может съехать."));
    }
    static string EngineName(string e) => e switch { "soffice" => "LibreOffice", "soffice-pdf" => "LibreOffice (импорт PDF)", "pandoc" => "Pandoc", "calibre" => "Calibre", "poppler" => "Poppler", "magick" => "ImageMagick", _ => e };

    // ---------------- actions ----------------
    TextBox _outBox;
    UIElement BuildActions()
    {
        var sp = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        var outDir = Store.Get("outDir", Ui.DefaultOut);
        bool beside = Store.GetBool("beside", false);
        _outBox = Ui.Text(outDir, t => Store.Set("outDir", t));
        _outBox.IsEnabled = !beside;
        var pattern = Ui.Text(Store.Get("pattern_" + Key, "{name}"), t => Store.Set("pattern_" + Key, t), "{name} — имя исходника, {fmt} — формат, {date} — дата, {time} — время");
        var outRow = new DockPanel();
        var pick = DockRight(Ui.Btn("…", () => { var d = Ui.PickFolder("Куда сохранять"); if (d != null) _outBox.Text = d; }));
        var open = DockRight(Ui.Btn("📂", () => { Directory.CreateDirectory(_outBox.Text); Ui.Open(_outBox.Text); }));
        outRow.Children.Add(open); outRow.Children.Add(pick); outRow.Children.Add(_outBox);
        var besideCb = Ui.Check("Сохранять рядом с исходным файлом", beside, v => { Store.Set("beside", v); _outBox.IsEnabled = !v; });
        var inner = new StackPanel();
        inner.Children.Add(Ui.Section("Сохранение"));
        inner.Children.Add(outRow); inner.Children.Add(besideCb);
        inner.Children.Add(Ui.Row("Имя файла ({name}, {fmt}, {date}, {time})", pattern));
        inner.Children.Add(_estimate);
        var buttons = new WrapPanel();
        if (Cat is Category.Video or Category.Image) buttons.Children.Add(Ui.Btn("👁 Предпросмотр", Preview, tip: "Сравнить исходник и результат"));
        if (Cat == Category.Video) { buttons.Children.Add(Ui.Btn("Объединить в один", MergeVideo)); buttons.Children.Add(Ui.Btn("Извлечь звук", ExtractAudio)); }
        if (Cat == Category.Audio) buttons.Children.Add(Ui.Btn("Объединить в один", MergeAudio));
        if (Cat == Category.Image) { buttons.Children.Add(Ui.Btn("Создать GIF", () => Sequence(JobKind.ImagesToGif))); buttons.Children.Add(Ui.Btn("Собрать PDF", () => Sequence(JobKind.ImagesToPdf))); }
        _convertBtn = Ui.Btn("Конвертировать", Convert, accent: true);
        _convertBtn.Padding = new Thickness(22, 10, 22, 10); _convertBtn.FontSize = 14;
        buttons.Children.Add(_convertBtn);
        inner.Children.Add(buttons);
        sp.Children.Add(Ui.Card(inner, new Thickness(0)));
        return sp;
    }

    void UpdateButtons()
    {
        if (_convertBtn == null) return;
        _convertBtn.Content = _files.Count > 1 ? $"Конвертировать ({_files.Count})" : "Конвертировать";
        _convertBtn.IsEnabled = _files.Count > 0;
    }

    void UpdateEstimate()
    {
        if (_estimate == null) return;
        if (_files.Count == 0) { _estimate.Text = ""; return; }
        long inSize = _files.Sum(f => f.Size);
        long est = 0; bool known = true;
        foreach (var f in _files)
        {
            if (Cat == Category.Video && f.Media != null) est += FfmpegConverter.Estimate((VideoOptions)(f.Custom ?? _opt), f.Media);
            else if (Cat == Category.Audio && f.Media != null) est += FfmpegConverter.EstimateAudio((AudioOptions)(f.Custom ?? _opt), f.Media);
            else known = false;
        }
        _estimate.Text = $"Файлов: {_files.Count} · исходный размер {Fmt.Size(inSize)}" + (known && est > 0 ? $"\nПримерный результат: ~{Fmt.Size(est)}" + (inSize > 0 ? $" ({est * 100.0 / inSize:0}%)" : "") : "");
    }

    (string dir, string pattern) Output(string input)
    {
        var dir = Store.GetBool("beside", false) ? Path.GetDirectoryName(input) : _outBox.Text;
        if (string.IsNullOrWhiteSpace(dir)) dir = Ui.DefaultOut;
        return (dir, Store.Get("pattern_" + Key, "{name}"));
    }

    void Save() => Store.Set("opt_" + Key, Json.Write(_opt));

    void Convert()
    {
        if (_files.Count == 0) return;
        Save();
        var jobs = new List<Job>();
        foreach (var f in _files)
        {
            var (dir, pat) = Output(f.Path);
            var cat = Cat;
            object opt = f.Custom != null ? f.Custom : CloneOpt();
            if (Cat == Category.Document && Formats.Detect(f.Path) == Category.Image && D.Format == "pdf") cat = Category.Document;
            jobs.Add(new Job { Category = cat, Options = opt, Inputs = { f.Path }, OutputDir = dir, NamePattern = pat });
        }
        Enqueue(jobs);
    }

    public void ConvertForTour() => Convert();

    void Enqueue(List<Job> jobs)
    {
        App.Queue.AddRange(jobs);
        MainWindow.Instance.ToastMsg($"В очереди: {jobs.Count}. Следите за прогрессом в «Массовая конвертация»");
        MainWindow.Instance.Go("batch");
    }

    List<string> Selected() { var s = _list.SelectedItems.Cast<FileItem>().Select(f => f.Path).ToList(); return s.Count > 1 ? s : _files.Select(f => f.Path).ToList(); }

    void MergeVideo()
    {
        var files = Selected(); if (files.Count < 2) { MainWindow.Instance.ToastMsg("Добавьте хотя бы 2 видео"); return; }
        Save(); var (dir, pat) = Output(files[0]);
        Enqueue(new() { new Job { Kind = JobKind.MergeVideo, Category = Category.Video, Options = CloneOpt(), Inputs = files, OutputDir = dir, NamePattern = pat == "{name}" ? "{name}_объединено" : pat } });
    }
    void MergeAudio()
    {
        var files = Selected(); if (files.Count < 2) { MainWindow.Instance.ToastMsg("Добавьте хотя бы 2 файла"); return; }
        Save(); var (dir, pat) = Output(files[0]);
        Enqueue(new() { new Job { Kind = JobKind.MergeAudio, Category = Category.Audio, Options = CloneOpt(), Inputs = files, OutputDir = dir, NamePattern = pat == "{name}" ? "{name}_объединено" : pat } });
    }
    void ExtractAudio()
    {
        if (_files.Count == 0) return;
        var jobs = _list.SelectedItems.Count > 0 ? _list.SelectedItems.Cast<FileItem>().ToList() : _files.ToList();
        Enqueue(jobs.Select(f => { var (dir, pat) = Output(f.Path); return new Job { Kind = JobKind.ExtractAudio, Category = Category.Audio, Options = new AudioOptions { Format = _extractFormat, Bitrate = Math.Max(192, V.AudioBitrate), Normalize = V.Normalize, TrimStart = V.TrimStart, TrimEnd = V.TrimEnd }, Inputs = { f.Path }, OutputDir = dir, NamePattern = pat }; }).ToList());
    }
    void Sequence(JobKind kind)
    {
        var files = Selected(); if (files.Count < 1) return;
        Save(); var (dir, pat) = Output(files[0]);
        var o = Json.Clone(I); o.Format = kind == JobKind.ImagesToGif ? "gif" : "pdf";
        Enqueue(new() { new Job { Kind = kind, Category = Category.Image, Options = o, Inputs = files, OutputDir = dir, NamePattern = pat == "{name}" ? (kind == JobKind.ImagesToGif ? "{name}_анимация" : "{name}_альбом") : pat } });
    }

    void Preview()
    {
        var f = _list.SelectedItem as FileItem ?? _files.FirstOrDefault();
        if (f == null) { MainWindow.Instance.ToastMsg("Сначала добавьте файл"); return; }
        PreviewWindow.Show(Window.GetWindow(this), f.Path, f.Custom ?? CloneOpt());
    }
}
