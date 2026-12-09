using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Microsoft.Win32;
using Nexonic.Core;

namespace Nexonic.App;

/// <summary>
/// The Converter tab: files added by drag and drop or Add Files, a task and a format for them, editing options, and the
/// list of conversions with their progress. Each file is its own job, except tasks that make one result from several
/// files (join, merge, pictures to PDF, replace the sound).
/// </summary>
public sealed class ConverterView : UserControl
{
    /// <summary>One conversion in the list (the UI's view of a ConverterQueue.Job).</summary>
    public sealed class JobRow(ConverterQueue.Job job) : INotifyPropertyChanged
    {
        public ConverterQueue.Job Job { get; } = job;
        public string Title => Job.Title;
        public string Work => Describe(Job);
        public double Percent => Job.Progress * 100;
        public string Status => Job.State switch
        {
            ConvertState.Queued => L.T("Waiting"),
            ConvertState.Converting => $"{Job.Progress * 100:0}%",
            ConvertState.Done => L.T("Done"),
            ConvertState.Failed => Job.Error ?? L.T("Failed"),
            _ => L.T("Cancelled"),
        };
        public event PropertyChangedEventHandler? PropertyChanged;
        public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    sealed record Choice(string Label, ConvertAction Action, string Format);

    readonly ConverterQueue queue;
    readonly ObservableCollection<JobRow> rows = new();
    readonly List<string> files = new();
    readonly ListBox fileList = new() { Height = 92, SelectionMode = SelectionMode.Extended };
    readonly ComboBox task = new() { MinWidth = 300 };
    readonly ComboBox quality = Combo((L.T("Best"), ConvertQuality.Best), (L.T("Balanced"), ConvertQuality.Balanced), (L.T("Smaller file"), ConvertQuality.Small));
    readonly TextBlock hint = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
    readonly TextBox folder = new() { MinWidth = 280 };
    readonly Expander more = new() { Header = L.T("Edit and more options"), Margin = new Thickness(0, 6, 0, 0) };

    // Picture
    readonly StackPanel pictureGroup = new();
    readonly ComboBox size = Combo((L.T("Original size"), 0), ("3840 (4K)", 3840), ("2560 (1440p)", 2560), ("1920 (1080p)", 1920), ("1280 (720p)", 1280),
        ("854 (480p)", 854), ("640 (360p)", 640), ("320", 320));
    readonly TextBox cropLeft = Small(), cropTop = Small(), cropRight = Small(), cropBottom = Small();
    readonly ComboBox rotate = Combo((L.T("No turn"), 0), ("90°", 90), ("180°", 180), ("270°", 270));
    readonly CheckBox flipH = new() { Content = L.T("Flip left to right") }, flipV = new() { Content = L.T("Flip upside down") };
    readonly CheckBox gray = new() { Content = L.T("Black and white") }, deinterlace = new() { Content = L.T("Fix interlaced lines") };
    // Time
    readonly StackPanel timeGroup = new();
    readonly TextBox start = Small(70), end = Small(70), fadeIn = Small(), fadeOut = Small(), every = Small();
    readonly ComboBox speed = Combo(("0.25×", 0.25), ("0.5×", 0.5), ("0.75×", 0.75), (L.T("Normal"), 1.0), ("1.25×", 1.25), ("1.5×", 1.5), ("2×", 2.0), ("3×", 3.0), ("4×", 4.0));
    readonly ComboBox fps = Combo((L.T("Original"), 0), ("15", 15), ("24", 24), ("25", 25), ("30", 30), ("50", 50), ("60", 60));
    readonly StackPanel everyLine = new() { Orientation = Orientation.Horizontal };
    // Sound
    readonly StackPanel soundGroup = new();
    readonly ComboBox volume = Combo(("25%", 25), ("50%", 50), ("75%", 75), ("100%", 100), ("125%", 125), ("150%", 150), ("200%", 200), ("300%", 300));
    readonly CheckBox normalize = new() { Content = L.T("Even out loudness") }, mute = new() { Content = L.T("Remove the sound") }, mono = new() { Content = L.T("Mono") };
    readonly TextBox targetSize = Small(70);
    // Add
    readonly StackPanel addGroup = new();
    readonly TextBox watermarkText = new() { MinWidth = 220 }, logo = new() { MinWidth = 220 }, subtitles = new() { MinWidth = 220 };
    readonly ComboBox corner = Combo((L.T("Bottom right"), Corner.BottomRight), (L.T("Bottom left"), Corner.BottomLeft), (L.T("Top right"), Corner.TopRight),
        (L.T("Top left"), Corner.TopLeft), (L.T("Center"), Corner.Center));
    readonly CheckBox burn = new() { Content = L.T("Draw them into the picture") };
    readonly StackPanel subtitleLine = new() { Orientation = Orientation.Horizontal };
    // PDF
    readonly StackPanel pagesGroup = new();
    readonly TextBox pages = new() { MinWidth = 160 };

    readonly DataGrid list = new()
    {
        AutoGenerateColumns = false, IsReadOnly = true, HeadersVisibility = DataGridHeadersVisibility.Column, SelectionMode = DataGridSelectionMode.Extended,
        RowHeight = 30, BorderThickness = new Thickness(0), GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, MinHeight = 120,
    };

    public ConverterView(ConverterQueue queue)
    {
        this.queue = queue;
        foreach (var j in queue.Jobs) rows.Insert(0, new JobRow(j));
        queue.Changed += job => Dispatcher.BeginInvoke(() => Update(job));
        SetResourceReference(BackgroundProperty, "Win.Panel");
        // Files dropped anywhere on the tab are added (not opened as new downloads by the main window).
        AllowDrop = true;
        DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        Drop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] dropped) AddFiles(dropped); e.Handled = true; };

        var root = new DockPanel { Margin = new Thickness(16, 12, 16, 12) };
        var form = new StackPanel();
        var head = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        head.Children.Add(new TextBlock { Text = L.T("Converter"), FontSize = 18, FontWeight = FontWeights.SemiBold });
        head.Children.Add(Muted(L.T("Convert and edit videos, sounds, pictures, PDFs and Office files on this computer. The originals are kept; results are saved next to them unless you choose a folder.")));
        form.Children.Add(head);

        // Files
        var drop = new Border { CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Padding = new Thickness(10) };
        drop.SetResourceReference(Border.BorderBrushProperty, "Win.Border");
        drop.SetResourceReference(Border.BackgroundProperty, "Win.Back");
        var filesPanel = new DockPanel();
        var fileButtons = Line(Muted(L.T("Drop files here, or")), MakeButton(L.T("Add Files…"), OnBrowse),
            MakeButton(L.T("Remove"), () => { foreach (var f in fileList.SelectedItems.Cast<string>().ToList()) files.Remove(f); FilesChanged(); }),
            MakeButton(L.T("Clear"), () => { files.Clear(); FilesChanged(); }));
        DockPanel.SetDock(fileButtons, Dock.Top);
        filesPanel.Children.Add(fileButtons);
        fileList.SetResourceReference(BackgroundProperty, "Win.Panel");
        filesPanel.Children.Add(fileList);
        drop.Child = filesPanel;
        form.Children.Add(drop);

        // What to do
        var grid = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        void Row(string label, UIElement control)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 12, 4) };
            Grid.SetRow(l, grid.RowDefinitions.Count - 1);
            Grid.SetRow(control, grid.RowDefinitions.Count - 1);
            Grid.SetColumn(control, 1);
            grid.Children.Add(l);
            grid.Children.Add(control);
        }
        task.SelectionChanged += (_, _) => TaskChanged();
        Row(L.T("Convert to"), Line(task, hint));
        quality.SelectedIndex = 1;
        Row(L.T("Quality"), Line(quality));
        Row(L.T("Save in"), Line(folder, MakeButton(L.T("Choose…"), () =>
        {
            var d = new OpenFolderDialog { Title = L.T("Where converted files are saved") };
            if (d.ShowDialog(Window.GetWindow(this)) == true) folder.Text = d.FolderName;
        }), Muted(L.T("(empty: next to each file)"))));
        form.Children.Add(grid);

        // Editing options, grouped; only the groups that fit the files and the task are shown.
        size.SelectedIndex = 0; rotate.SelectedIndex = 0; speed.SelectedIndex = 3; fps.SelectedIndex = 0; volume.SelectedIndex = 3; corner.SelectedIndex = 0;
        every.Text = "1";
        var options = new StackPanel { Margin = new Thickness(4, 6, 0, 0) };
        pictureGroup.Children.Add(Heading(L.T("Picture")));
        pictureGroup.Children.Add(Line(Muted(L.T("Size")), size, Muted(L.T("Cut off (pixels): left")), cropLeft, Muted(L.T("top")), cropTop, Muted(L.T("right")), cropRight, Muted(L.T("bottom")), cropBottom));
        pictureGroup.Children.Add(Line(Muted(L.T("Turn")), rotate, flipH, flipV, gray, deinterlace));
        timeGroup.Children.Add(Heading(L.T("Time")));
        timeGroup.Children.Add(Line(Muted(L.T("From")), start, Muted(L.T("to")), end, Muted(L.T("(like 1:30; for Cut Part, or to convert only a part)"))));
        timeGroup.Children.Add(Line(Muted(L.T("Speed")), speed, Muted(L.T("Fade in")), fadeIn, Muted(L.T("Fade out")), fadeOut, Muted(L.T("seconds")), Muted(L.T("Frame rate")), fps));
        foreach (var c in new UIElement[] { Muted(L.T("One picture every")), every, Muted(L.T("seconds")) }) everyLine.Children.Add(c);
        timeGroup.Children.Add(everyLine);
        soundGroup.Children.Add(Heading(L.T("Sound and size")));
        soundGroup.Children.Add(Line(Muted(L.T("Volume")), volume, normalize, mono, mute));
        soundGroup.Children.Add(Line(Muted(L.T("Make the file about")), targetSize, Muted(L.T("MB (empty: by quality; e.g. 10 for Discord, 25 for email)"))));
        addGroup.Children.Add(Heading(L.T("Add")));
        addGroup.Children.Add(Line(Muted(L.T("Text")), watermarkText, Muted(L.T("Logo")), logo, MakeButton(L.T("Choose…"), () => Pick(logo, L.T("Pictures") + "|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif")), Muted(L.T("Where")), corner));
        foreach (var c in new UIElement[] { Muted(L.T("Subtitles")), subtitles, MakeButton(L.T("Choose…"), () => Pick(subtitles, L.T("Subtitles") + "|*.srt;*.vtt;*.ass;*.ssa")), burn })
        {
            if (c is FrameworkElement fe) { fe.Margin = new Thickness(0, 0, 6, 0); fe.VerticalAlignment = VerticalAlignment.Center; }
            subtitleLine.Children.Add(c);
        }
        subtitleLine.Margin = new Thickness(0, 3, 0, 3);
        addGroup.Children.Add(subtitleLine);
        pagesGroup.Children.Add(Heading(L.T("Pages")));
        pagesGroup.Children.Add(Line(Muted(L.T("Pages to keep")), pages, Muted(L.T("(like 1-3, 5, 8-)"))));
        foreach (var g in new[] { pictureGroup, timeGroup, soundGroup, addGroup, pagesGroup }) options.Children.Add(g);
        more.Content = options;
        form.Children.Add(more);

        var go = MakeButton(L.T("Convert"), OnConvert, accent: true);
        go.HorizontalAlignment = HorizontalAlignment.Left;
        go.Margin = new Thickness(0, 10, 0, 0);
        form.Children.Add(go);

        // Jobs
        var jobButtons = Line(new TextBlock { Text = L.T("Conversions"), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) },
            MakeButton(L.T("Open"), () => { foreach (var r in Picked()) if (r.Job.Output is { } o) Open(o); }),
            MakeButton(L.T("Show in Folder"), () => { if (Picked().FirstOrDefault()?.Job.Output is { } o) ShowInFolder(o); }),
            MakeButton(L.T("Cancel"), () => { foreach (var r in Picked()) queue.Cancel(r.Job.Id); }),
            MakeButton(L.T("Clear Finished"), () =>
            {
                queue.ClearFinished();
                foreach (var r in rows.Where(r => r.Job.State is ConvertState.Done or ConvertState.Failed or ConvertState.Cancelled).ToList()) rows.Remove(r);
            }));
        jobButtons.Margin = new Thickness(0, 14, 0, 6);
        form.Children.Add(jobButtons);
        DockPanel.SetDock(form, Dock.Top);
        root.Children.Add(form);

        list.ItemsSource = rows;
        list.SetResourceReference(BackgroundProperty, "Win.Panel");
        list.SetResourceReference(DataGrid.HorizontalGridLinesBrushProperty, "Win.GridLine");
        list.Columns.Add(new DataGridTextColumn { Header = L.T("File"), Binding = new Binding(nameof(JobRow.Title)), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        list.Columns.Add(new DataGridTextColumn { Header = L.T("Task"), Binding = new Binding(nameof(JobRow.Work)), Width = 170 });
        var bar = new FrameworkElementFactory(typeof(ProgressBar));
        bar.SetBinding(System.Windows.Controls.Primitives.RangeBase.ValueProperty, new Binding(nameof(JobRow.Percent)) { Mode = BindingMode.OneWay });
        bar.SetValue(HeightProperty, 10.0);
        bar.SetValue(MarginProperty, new Thickness(4, 0, 4, 0));
        list.Columns.Add(new DataGridTemplateColumn { Header = L.T("Progress"), Width = 120, CellTemplate = new DataTemplate { VisualTree = bar } });
        list.Columns.Add(new DataGridTextColumn { Header = L.T("Status"), Binding = new Binding(nameof(JobRow.Status)), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        list.MouseDoubleClick += (_, _) => { if (list.SelectedItem is JobRow { Job.Output: { } o }) Open(o); };
        root.Children.Add(list);

        Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        FilesChanged();
    }

    static string Describe(ConverterQueue.Job job) => job.Action switch
    {
        ConvertAction.Compress => L.T("Make smaller"),
        ConvertAction.Trim => L.T("Cut part"),
        ConvertAction.Join => L.T("Join"),
        ConvertAction.AddSound => L.T("Replace the sound"),
        ConvertAction.Frames => L.T("Pictures from video"),
        ConvertAction.PdfMerge => L.T("Merge PDFs"),
        ConvertAction.PdfSplit => L.T("Split PDF"),
        ConvertAction.PdfPages => L.T("Keep pages"),
        ConvertAction.PdfToText => L.T("PDF to text"),
        ConvertAction.PdfToWord => L.T("PDF to Word"),
        ConvertAction.PdfToExcel => L.T("PDF to Excel"),
        ConvertAction.ImagesToPdf => L.T("Pictures to PDF"),
        ConvertAction.PdfImages => L.T("Save pictures"),
        ConvertAction.OfficeToPdf => L.T("Office to PDF"),
        _ => $"→ {Converter.Extension(job.Options.Format).ToUpperInvariant()}{(job.Options.Format == "mp4-hevc" ? " (H.265)" : "")}",
    };

    // ---- files ----

    /// <summary>Adds files (from the download list, a drop or Add Files) and, optionally, picks a format for them.</summary>
    public void AddFiles(IEnumerable<string> paths, string? format = null)
    {
        foreach (var p in paths.Where(File.Exists))
            if (!files.Contains(p, StringComparer.OrdinalIgnoreCase)) files.Add(p);
        FilesChanged();
        if (format != null && task.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag is Choice { Action: ConvertAction.Convert } c && c.Format == format) is { } item)
            task.SelectedItem = item;
    }

    /// <summary>Converts the files straight away (the download list's "Convert" menu).</summary>
    public void Start(IReadOnlyList<string> paths, ConvertAction action, string format)
    {
        foreach (var p in paths) Add(new[] { p }, action, new ConvertOptions { Format = format });
    }

    void OnBrowse()
    {
        var d = new OpenFileDialog
        {
            Multiselect = true, Title = L.T("Files to convert"),
            Filter = L.T("Videos, sounds, pictures and documents") + "|*.mp4;*.m4v;*.mkv;*.webm;*.mov;*.avi;*.wmv;*.flv;*.mpg;*.mpeg;*.ts;*.m2ts;*.mts;*.3gp;*.ogv;*.vob;"
                     + "*.mp3;*.m4a;*.aac;*.wav;*.flac;*.ogg;*.oga;*.opus;*.wma;*.aiff;*.aif;*.mka;*.ac3;*.jpg;*.jpeg;*.png;*.webp;*.bmp;*.gif;*.tif;*.tiff;*.ico;"
                     + "*.pdf;*.doc;*.docx;*.odt;*.rtf;*.xls;*.xlsx;*.ods;*.csv;*.ppt;*.pptx;*.odp|" + L.T("All files") + "|*.*",
        };
        if (d.ShowDialog(Window.GetWindow(this)) == true) AddFiles(d.FileNames);
    }

    void Pick(TextBox box, string filter)
    {
        var d = new OpenFileDialog { Filter = filter + "|" + L.T("All files") + "|*.*" };
        if (d.ShowDialog(Window.GetWindow(this)) == true) box.Text = d.FileName;
    }

    void FilesChanged()
    {
        fileList.Items.Clear();
        foreach (var f in files) fileList.Items.Add(f);
        var previous = (task.SelectedItem as ComboBoxItem)?.Tag as Choice;
        task.Items.Clear();
        foreach (var c in Choices()) task.Items.Add(new ComboBoxItem { Content = c.Label, Tag = c });
        task.SelectedItem = task.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag is Choice c && c == previous) ?? task.Items.OfType<ComboBoxItem>().FirstOrDefault();
        TaskChanged();
    }

    /// <summary>What the added files can be turned into: the formats all of them share, then the other tasks.</summary>
    List<Choice> Choices()
    {
        var c = new List<Choice>();
        if (files.Count == 0) return c;
        var kinds = files.Select(Converter.KindOf).ToList();
        var shared = files.Select(f => Converter.TargetsFor(Converter.KindOf(f)).Select(t => t.Format).ToHashSet()).Aggregate((a, b) => { a.IntersectWith(b); return a; });
        foreach (var t in Converter.TargetsFor(Converter.KindOf(files[0])).Where(t => shared.Contains(t.Format)))
            c.Add(new Choice(L.T(t.Label), ConvertAction.Convert, t.Format));
        bool All(params ConvertKind[] k) => kinds.All(k.Contains);
        if (All(ConvertKind.Video, ConvertKind.Audio, ConvertKind.Image)) c.Add(new Choice(L.T("Make smaller (same format)"), ConvertAction.Compress, ""));
        if (All(ConvertKind.Video, ConvertKind.Audio))
        {
            c.Add(new Choice(L.T("Cut part (choose From and To)"), ConvertAction.Trim, ""));
            if (files.Count > 1)
            {
                var sound = All(ConvertKind.Audio);
                c.Add(new Choice(sound ? L.T("Join into one MP3") : L.T("Join into one MP4"), ConvertAction.Join, sound ? "mp3" : "mp4"));
            }
        }
        if (All(ConvertKind.Video)) c.Add(new Choice(L.T("Save pictures from the video"), ConvertAction.Frames, ""));
        if (files.Count == 2 && kinds[0] == ConvertKind.Video && kinds[1] is ConvertKind.Audio or ConvertKind.Video)
            c.Add(new Choice(L.T("Replace the video's sound with the second file's"), ConvertAction.AddSound, ""));
        if (All(ConvertKind.Image) && files.Count > 1) c.Add(new Choice(L.T("Put all pictures into one PDF"), ConvertAction.ImagesToPdf, "pdf"));
        if (All(ConvertKind.Pdf))
        {
            if (files.Count > 1) c.Add(new Choice(L.T("Merge into one PDF"), ConvertAction.PdfMerge, "pdf"));
            c.Add(new Choice(L.T("Split into one PDF per page"), ConvertAction.PdfSplit, ""));
            c.Add(new Choice(L.T("Keep only some pages"), ConvertAction.PdfPages, "pdf"));
            c.Add(new Choice(L.T("Save the pictures inside"), ConvertAction.PdfImages, ""));
        }
        return c;
    }

    void TaskChanged()
    {
        var choice = (task.SelectedItem as ComboBoxItem)?.Tag as Choice;
        var kinds = files.Select(Converter.KindOf).Distinct().ToList();
        var media = kinds.Count > 0 && kinds.All(k => k is ConvertKind.Video or ConvertKind.Audio or ConvertKind.Image);
        var video = kinds.Contains(ConvertKind.Video);
        var picture = video || kinds.Contains(ConvertKind.Image);
        var sound = kinds.Any(k => k is ConvertKind.Video or ConvertKind.Audio);
        var target = choice?.Format ?? "";
        var toSound = target is "mp3" or "m4a" or "wav" or "flac" or "ogg" or "opus" or "wma" or "aiff" or "ac3" or "m4r";
        var editable = media && choice?.Action is ConvertAction.Convert or ConvertAction.Trim or ConvertAction.Compress or ConvertAction.Join or ConvertAction.Frames;
        Show(pictureGroup, editable && picture && !toSound);
        Show(timeGroup, editable && sound);
        Show(everyLine, choice?.Action == ConvertAction.Frames);
        Show(soundGroup, editable && sound && choice?.Action != ConvertAction.Frames);
        Show(addGroup, editable && picture && !toSound && choice?.Action != ConvertAction.Frames);
        Show(subtitleLine, video);
        Show(pagesGroup, choice?.Action == ConvertAction.PdfPages);
        deinterlace.Visibility = video ? Visibility.Visible : Visibility.Collapsed;
        mute.Visibility = video && !toSound ? Visibility.Visible : Visibility.Collapsed;
        quality.IsEnabled = media && choice?.Action is not ConvertAction.Compress;
        more.Visibility = editable || choice?.Action == ConvertAction.PdfPages ? Visibility.Visible : Visibility.Collapsed;
        if (choice?.Action == ConvertAction.PdfPages) more.IsExpanded = true;
        hint.Text = files.Count == 0 ? L.T("Add files to see what they can become.")
            : choice == null ? L.T("These files can't be converted together. Add files of one kind.")
            : choice.Action == ConvertAction.OfficeToPdf || kinds.Contains(ConvertKind.Document) ? L.T("Uses LibreOffice (free) or Microsoft Office, if installed.")
            : target == "docx" ? L.T("The text, page by page (the layout is not kept).")
            : target == "xlsx" ? L.T("Text in rows and columns, one sheet per page.")
            : target == "mp4-hevc" ? L.T("About half the size of H.264; plays on recent phones, TVs and computers.")
            : "";
        hint.Visibility = hint.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    static void Show(UIElement e, bool visible) => e.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

    // ---- converting ----

    void OnConvert()
    {
        if (files.Count == 0 || (task.SelectedItem as ComboBoxItem)?.Tag is not Choice choice) return;
        var owner = Window.GetWindow(this);
        if (choice.Action == ConvertAction.Trim && Time(start.Text) == null && Time(end.Text) == null)
        {
            MessageBox.Show(owner, L.T("Type where the part starts (From) or ends (To), like 1:30."), "Nexonic");
            return;
        }
        if (choice.Action == ConvertAction.PdfPages && string.IsNullOrWhiteSpace(pages.Text))
        {
            MessageBox.Show(owner, L.T("Type which pages to keep, like 1-3, 5."), "Nexonic");
            return;
        }
        var o = new ConvertOptions
        {
            Format = choice.Format,
            Quality = Tag<ConvertQuality>(quality),
            Folder = string.IsNullOrWhiteSpace(folder.Text) ? null : folder.Text.Trim(),
            Pages = pages.Text,
        };
        if (more.Visibility == Visibility.Visible)
        {
            if (pictureGroup.Visibility == Visibility.Visible)
            {
                o.MaxWidth = Tag<int>(size) is > 0 and var w ? w : null;
                o.CropLeft = Number(cropLeft); o.CropTop = Number(cropTop); o.CropRight = Number(cropRight); o.CropBottom = Number(cropBottom);
                o.Rotate = Tag<int>(rotate);
                o.FlipHorizontal = flipH.IsChecked == true; o.FlipVertical = flipV.IsChecked == true;
                o.Grayscale = gray.IsChecked == true; o.Deinterlace = deinterlace.IsChecked == true && deinterlace.Visibility == Visibility.Visible;
            }
            if (timeGroup.Visibility == Visibility.Visible)
            {
                o.Start = Time(start.Text); o.End = Time(end.Text);
                o.Speed = Tag<double>(speed);
                o.FadeIn = Seconds(fadeIn); o.FadeOut = Seconds(fadeOut);
                o.FrameRate = Tag<int>(fps) is > 0 and var f ? f : null;
                o.FrameEvery = Math.Max(0.04, Seconds(every) is > 0 and var s ? s : 1);
            }
            if (soundGroup.Visibility == Visibility.Visible)
            {
                o.Volume = Tag<int>(volume);
                o.Normalize = normalize.IsChecked == true;
                o.Channels = mono.IsChecked == true ? 1 : null;
                o.Mute = mute.IsChecked == true && mute.Visibility == Visibility.Visible;
                o.TargetSizeMB = double.TryParse(targetSize.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var mb) && mb > 0 ? mb : null;
            }
            if (addGroup.Visibility == Visibility.Visible)
            {
                o.WatermarkText = string.IsNullOrWhiteSpace(watermarkText.Text) ? null : watermarkText.Text;
                o.WatermarkImage = string.IsNullOrWhiteSpace(logo.Text) ? null : logo.Text.Trim();
                o.WatermarkCorner = Tag<Corner>(corner);
                if (subtitleLine.Visibility == Visibility.Visible && !string.IsNullOrWhiteSpace(subtitles.Text))
                {
                    o.Subtitles = subtitles.Text.Trim();
                    o.BurnSubtitles = burn.IsChecked == true;
                }
            }
        }
        if (choice.Action is ConvertAction.Join or ConvertAction.PdfMerge or ConvertAction.ImagesToPdf or ConvertAction.AddSound)
            Add(files.ToList(), choice.Action, o);
        else
            foreach (var f in files) Add(new[] { f }, choice.Action, o.Clone());
        files.Clear();
        FilesChanged();
    }

    void Add(IReadOnlyList<string> inputs, ConvertAction action, ConvertOptions options)
    {
        var job = queue.Add(inputs, action, options);
        if (rows.All(r => r.Job.Id != job.Id)) rows.Insert(0, new JobRow(job));
    }

    void Update(ConverterQueue.Job job)
    {
        var row = rows.FirstOrDefault(r => r.Job.Id == job.Id);
        if (row == null) rows.Insert(0, new JobRow(job));
        else row.Refresh();
    }

    /// <summary>"90", "1:30" or "1:02:03.5" (hours:minutes:seconds); empty or unreadable = not set.</summary>
    public static TimeSpan? Time(string text)
    {
        var parts = text.Trim().Split(':');
        if (parts.Length is 0 or > 3 || parts[0].Length == 0) return null;
        double seconds = 0;
        foreach (var p in parts)
        {
            if (!double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) || n < 0) return null;
            seconds = seconds * 60 + n;
        }
        return TimeSpan.FromSeconds(seconds);
    }

    static int Number(TextBox box) => int.TryParse(box.Text.Trim(), out var n) && n > 0 ? n : 0;
    static double Seconds(TextBox box) => double.TryParse(box.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : 0;
    static T Tag<T>(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag is T t ? t : default!;

    List<JobRow> Picked() => list.SelectedItems.OfType<JobRow>().ToList();

    static void Open(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch { }
    }

    static void ShowInFolder(string path)
    {
        try { Process.Start("explorer.exe", Directory.Exists(path) ? $"\"{path}\"" : $"/select,\"{path}\""); } catch { }
    }

    // ---- small builders ----

    static ComboBox Combo<T>(params (string Label, T Value)[] items)
    {
        var c = new ComboBox { MinWidth = 90 };
        foreach (var (label, value) in items) c.Items.Add(new ComboBoxItem { Content = label, Tag = value });
        return c;
    }

    static TextBox Small(double width = 44) => new() { Width = width, VerticalContentAlignment = VerticalAlignment.Center };

    static TextBlock Heading(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 2) };

    static TextBlock Muted(string text)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 6, 2) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Win.Muted");
        return t;
    }

    static WrapPanel Line(params UIElement[] children)
    {
        var p = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 3) };
        foreach (var c in children)
        {
            if (c is FrameworkElement f && c is not TextBlock) f.Margin = new Thickness(0, 2, 8, 2);
            if (c is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Center;
            p.Children.Add(c);
        }
        return p;
    }

    static Button MakeButton(string text, Action click, bool accent = false)
    {
        var b = new Button { Content = text, Padding = new Thickness(12, 4, 12, 4), Cursor = System.Windows.Input.Cursors.Hand };
        if (accent)
        {
            b.Background = new SolidColorBrush(Color.FromRgb(0x1F, 0x6F, 0xEB));
            b.Foreground = Brushes.White;
            b.BorderThickness = new Thickness(0);
            b.Padding = new Thickness(22, 6, 22, 6);
        }
        b.Click += (_, _) => click();
        return b;
    }
}
