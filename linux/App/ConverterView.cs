using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Nexonic.Core;
using Nexonic.Linux;

namespace Nexonic.App;

/// <summary>
/// The Converter tab: files added by drag and drop or Add Files, a task and a format for them, editing options, and the
/// list of conversions with their progress. Each file is its own job, except tasks that make one result from several
/// files (join, merge, pictures to PDF, replace the sound).
/// </summary>
public sealed class ConverterView : UserControl
{
    sealed record Choice(string Label, ConvertAction Action, string Format);

    /// <summary>One conversion in the list.</summary>
    sealed class JobLine : Border
    {
        public readonly ConverterQueue.Job Job;
        readonly TextBlock status = new() { FontSize = 12, Opacity = 0.75, TextWrapping = TextWrapping.Wrap };
        readonly ProgressBar bar = new() { Minimum = 0, Maximum = 100, Height = 8, MinWidth = 120, VerticalAlignment = VerticalAlignment.Center };

        public JobLine(ConverterQueue.Job job)
        {
            Job = job;
            Padding = new Thickness(10, 6);
            BorderBrush = Ui.Line;
            BorderThickness = new Thickness(0, 0, 0, 1);
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,170,140") };
            var name = new StackPanel();
            name.Children.Add(new TextBlock { Text = job.Title, TextTrimming = TextTrimming.CharacterEllipsis });
            name.Children.Add(status);
            grid.Children.Add(name);
            var work = Ui.Muted(Describe(job), 12);
            work.VerticalAlignment = VerticalAlignment.Center;
            work.Margin = new Thickness(8, 0);
            Grid.SetColumn(work, 1);
            grid.Children.Add(work);
            Grid.SetColumn(bar, 2);
            grid.Children.Add(bar);
            Child = grid;
            Refresh();
        }

        public void Refresh()
        {
            bar.Value = Job.Progress * 100;
            status.Text = Job.State switch
            {
                ConvertState.Queued => L.T("Waiting"),
                ConvertState.Converting => $"{Job.Progress * 100:0}%",
                ConvertState.Done => L.T("Done") + " · " + Path.GetFileName(Job.Output ?? ""),
                ConvertState.Failed => Job.Error ?? L.T("Failed"),
                _ => L.T("Cancelled"),
            };
            status.Foreground = Job.State switch { ConvertState.Done => Ui.Good, ConvertState.Failed => Ui.Bad, _ => null };
        }
    }

    readonly ConverterQueue queue;
    readonly List<string> files = new();
    readonly ListBox fileList = new() { Height = 100, SelectionMode = SelectionMode.Multiple };
    readonly ComboBox task = new() { MinWidth = 300 };
    readonly ComboBox quality = Combo((L.T("Best"), ConvertQuality.Best), (L.T("Balanced"), ConvertQuality.Balanced), (L.T("Smaller file"), ConvertQuality.Small));
    readonly TextBlock hint = Ui.Muted("", 12);
    readonly TextBox folder = new() { MinWidth = 280, Watermark = L.T("Next to each file") };
    readonly Expander more = new() { Header = L.T("Edit and more options"), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch };

    // Picture
    readonly StackPanel pictureGroup = new() { Spacing = 2 };
    readonly ComboBox size = Combo((L.T("Original size"), 0), ("3840 (4K)", 3840), ("2560 (1440p)", 2560), ("1920 (1080p)", 1920), ("1280 (720p)", 1280),
        ("854 (480p)", 854), ("640 (360p)", 640), ("320", 320));
    readonly TextBox cropLeft = Small(), cropTop = Small(), cropRight = Small(), cropBottom = Small();
    readonly ComboBox rotate = Combo((L.T("No turn"), 0), ("90°", 90), ("180°", 180), ("270°", 270));
    readonly CheckBox flipH = new() { Content = L.T("Flip left to right") }, flipV = new() { Content = L.T("Flip upside down") };
    readonly CheckBox gray = new() { Content = L.T("Black and white") }, deinterlace = new() { Content = L.T("Fix interlaced lines") };
    // Time
    readonly StackPanel timeGroup = new() { Spacing = 2 };
    readonly TextBox start = Small(80, "0:30"), end = Small(80, "1:45"), fadeIn = Small(), fadeOut = Small(), every = Small(60, "1");
    readonly ComboBox speed = Combo(("0.25×", 0.25), ("0.5×", 0.5), ("0.75×", 0.75), (L.T("Normal"), 1.0), ("1.25×", 1.25), ("1.5×", 1.5), ("2×", 2.0), ("3×", 3.0), ("4×", 4.0));
    readonly ComboBox fps = Combo((L.T("Original"), 0), ("15", 15), ("24", 24), ("25", 25), ("30", 30), ("50", 50), ("60", 60));
    readonly WrapPanel everyLine;
    // Sound
    readonly StackPanel soundGroup = new() { Spacing = 2 };
    readonly ComboBox volume = Combo(("25%", 25), ("50%", 50), ("75%", 75), ("100%", 100), ("125%", 125), ("150%", 150), ("200%", 200), ("300%", 300));
    readonly CheckBox normalize = new() { Content = L.T("Even out loudness") }, mute = new() { Content = L.T("Remove the sound") }, mono = new() { Content = L.T("Mono") };
    readonly TextBox targetSize = Small(80);
    // Add
    readonly StackPanel addGroup = new() { Spacing = 2 };
    readonly TextBox watermarkText = new() { MinWidth = 220 }, logo = new() { MinWidth = 220 }, subtitles = new() { MinWidth = 220 };
    readonly ComboBox corner = Combo((L.T("Bottom right"), Corner.BottomRight), (L.T("Bottom left"), Corner.BottomLeft), (L.T("Top right"), Corner.TopRight),
        (L.T("Top left"), Corner.TopLeft), (L.T("Center"), Corner.Center));
    readonly CheckBox burn = new() { Content = L.T("Draw them into the picture") };
    readonly WrapPanel subtitleLine;
    // PDF
    readonly StackPanel pagesGroup = new() { Spacing = 2 };
    readonly TextBox pages = new() { MinWidth = 160, Watermark = "1-3, 5" };
    readonly TextBlock pagesLabel = Caption(""), pagesHint = Caption("");
    readonly WrapPanel pagesLine, splitEveryLine, insertLine;
    readonly TextBox splitEvery = Small(60), insertAfter = Small(60);
    // Cut and split (videos and sounds)
    readonly StackPanel cutGroup = new() { Spacing = 2 }, splitGroup = new() { Spacing = 2 };
    readonly Image preview = new() { Width = 320, Height = 180, Stretch = Stretch.Uniform };
    readonly TextBlock noPicture = new() { Foreground = Brushes.Gainsboro, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    readonly Slider scrub = new() { Width = 320, Minimum = 0, Maximum = 1, IsSnapToTickEnabled = false };
    readonly TextBlock at = Caption("0:00 / 0:00");
    readonly TextBox cutFrom = Small(90, "0:10"), cutTo = Small(90, "0:45");
    readonly ListBox parts = new() { Height = 96, MinWidth = 260, SelectionMode = SelectionMode.Multiple };
    readonly List<MediaPart> partList = new();
    readonly RadioButton keepParts = new() { Content = L.T("Keep only these parts"), IsChecked = true, GroupName = "cut" },
        removeParts = new() { Content = L.T("Take these parts out"), GroupName = "cut" };
    readonly TextBox splitMinutes = Small(70, "10"), splitAt = new() { MinWidth = 220, Watermark = "1:30, 5:00" };
    string? previewFile;
    TimeSpan previewLength;
    CancellationTokenSource? frameLoad;
    readonly DispatcherTimer frameTimer = new() { Interval = TimeSpan.FromMilliseconds(120) };

    readonly ListBox jobs = new() { SelectionMode = SelectionMode.Multiple, Background = Brushes.Transparent, MinHeight = 120 };

    public ConverterView(ConverterQueue queue)
    {
        this.queue = queue;
        foreach (var j in queue.Jobs) jobs.Items.Insert(0, new JobLine(j));
        queue.Changed += job => Dispatcher.UIThread.Post(() => Update(job));
        // Files dropped anywhere on the tab are added (not opened as new downloads by the main window).
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) => { e.DragEffects = e.Data.Contains(DataFormats.Files) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; });
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            if (e.Data.GetFiles() is { } dropped) AddFiles(dropped.Select(f => f.TryGetLocalPathSafe()).OfType<string>());
            e.Handled = true;
        });

        var root = new StackPanel { Margin = new Thickness(18, 14), Spacing = 4 };
        root.Children.Add(Ui.Title(L.T("Converter")));
        root.Children.Add(Ui.Muted(L.T("Convert and edit videos, sounds, pictures, PDFs and Office files on this computer. The originals are kept; results are saved next to them unless you choose a folder.")));

        // Files
        var drop = new Border { BorderBrush = Ui.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(10), Background = Ui.Shade, Margin = new Thickness(0, 8, 0, 0) };
        var filesPanel = new DockPanel();
        var fileButtons = Line(Caption(L.T("Drop files here, or")), SmallButton(L.T("Add Files…"), () => _ = OnBrowse()),
            SmallButton(L.T("Remove"), () => { foreach (var f in fileList.SelectedItems?.OfType<string>().ToList() ?? new()) files.Remove(f); FilesChanged(); }),
            SmallButton(L.T("Clear"), () => { files.Clear(); FilesChanged(); }),
            SmallButton("↑", () => MoveFile(-1)), SmallButton("↓", () => MoveFile(1)), Caption(L.T("(order for combining)")));
        DockPanel.SetDock(fileButtons, Dock.Top);
        filesPanel.Children.Add(fileButtons);
        filesPanel.Children.Add(fileList);
        drop.Child = filesPanel;
        root.Children.Add(drop);

        // What to do
        var form = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 10, 0, 0) };
        void Row(string label, Control control)
        {
            form.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 14, 4) };
            Grid.SetRow(l, form.RowDefinitions.Count - 1);
            Grid.SetRow(control, form.RowDefinitions.Count - 1);
            Grid.SetColumn(control, 1);
            form.Children.Add(l);
            form.Children.Add(control);
        }
        task.SelectionChanged += (_, _) => TaskChanged();
        Row(L.T("Convert to"), Line(task, hint));
        quality.SelectedIndex = 1;
        Row(L.T("Quality"), Line(quality));
        Row(L.T("Save in"), Line(folder, SmallButton(L.T("Choose…"), async () =>
        {
            if (TopLevel.GetTopLevel(this) is Window w && await Ui.PickFolder(w, folder.Text ?? "") is { } picked) folder.Text = picked;
        })));
        root.Children.Add(form);

        // Editing options, grouped; only the groups that fit the files and the task are shown.
        size.SelectedIndex = 0; rotate.SelectedIndex = 0; speed.SelectedIndex = 3; fps.SelectedIndex = 0; volume.SelectedIndex = 3; corner.SelectedIndex = 0;
        pictureGroup.Children.Add(Heading(L.T("Picture")));
        pictureGroup.Children.Add(Line(Caption(L.T("Size")), size, Caption(L.T("Cut off (pixels): left")), cropLeft, Caption(L.T("top")), cropTop, Caption(L.T("right")), cropRight, Caption(L.T("bottom")), cropBottom));
        pictureGroup.Children.Add(Line(Caption(L.T("Turn")), rotate, flipH, flipV, gray, deinterlace));
        timeGroup.Children.Add(Heading(L.T("Time")));
        timeGroup.Children.Add(Line(Caption(L.T("From")), start, Caption(L.T("to")), end, Caption(L.T("(like 1:30; for Cut Part, or to convert only a part)"))));
        timeGroup.Children.Add(Line(Caption(L.T("Speed")), speed, Caption(L.T("Fade in")), fadeIn, Caption(L.T("Fade out")), fadeOut, Caption(L.T("seconds")), Caption(L.T("Frame rate")), fps));
        everyLine = Line(Caption(L.T("One picture every")), every, Caption(L.T("seconds")));
        timeGroup.Children.Add(everyLine);
        soundGroup.Children.Add(Heading(L.T("Sound and size")));
        soundGroup.Children.Add(Line(Caption(L.T("Volume")), volume, normalize, mono, mute));
        soundGroup.Children.Add(Line(Caption(L.T("Make the file about")), targetSize, Caption(L.T("MB (empty: by quality; e.g. 10 for Discord, 25 for email)"))));
        addGroup.Children.Add(Heading(L.T("Add")));
        addGroup.Children.Add(Line(Caption(L.T("Text")), watermarkText, Caption(L.T("Logo")), logo, SmallButton(L.T("Choose…"), () => _ = Pick(logo, L.T("Pictures"), "*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp", "*.gif")),
            Caption(L.T("Where")), corner));
        subtitleLine = Line(Caption(L.T("Subtitles")), subtitles, SmallButton(L.T("Choose…"), () => _ = Pick(subtitles, L.T("Subtitles"), "*.srt", "*.vtt", "*.ass", "*.ssa")), burn);
        addGroup.Children.Add(subtitleLine);
        pagesGroup.Children.Add(Heading(L.T("Pages")));
        pagesLine = Line(pagesLabel, pages, pagesHint);
        pagesGroup.Children.Add(pagesLine);
        splitEveryLine = Line(Caption(L.T("or every")), splitEvery, Caption(L.T("pages a new file")));
        insertLine = Line(Caption(L.T("Put them in after page")), insertAfter, Caption(L.T("(0 = before the first page; the first file is the PDF, the others go in, in the list's order)")));
        pagesGroup.Children.Add(splitEveryLine);
        pagesGroup.Children.Add(insertLine);
        insertAfter.Text = "0";

        // Cut: a picture of the video where the slider is, Set Start / Set End, and the list of parts.
        cutGroup.Children.Add(Heading(L.T("Parts")));
        var previewBox = new Grid { Width = 320, Height = 180, HorizontalAlignment = HorizontalAlignment.Left, Background = Brushes.Black };
        previewBox.Children.Add(preview);
        previewBox.Children.Add(noPicture);
        cutGroup.Children.Add(previewBox);
        cutGroup.Children.Add(Line(scrub, at));
        cutGroup.Children.Add(Line(SmallButton(L.T("◀ 1 s"), () => Nudge(-1)), SmallButton(L.T("1 s ▶"), () => Nudge(1)),
            SmallButton(L.T("Set start"), () => cutFrom.Text = Clock(Here())), SmallButton(L.T("Set end"), () => cutTo.Text = Clock(Here()))));
        cutGroup.Children.Add(Line(Caption(L.T("From")), cutFrom, Caption(L.T("to")), cutTo, SmallButton(L.T("Add part"), () => _ = AddPart()),
            SmallButton(L.T("Remove part"), () =>
            {
                foreach (var i in (parts.SelectedItems?.OfType<string>().ToList() ?? new()).Select(x => parts.Items.IndexOf(x)).OrderByDescending(i => i)) partList.RemoveAt(i);
                ShowParts();
            })));
        cutGroup.Children.Add(parts);
        cutGroup.Children.Add(Line(keepParts, removeParts));
        cutGroup.Children.Add(Caption(L.T("Keep: only the parts in the list are saved, joined in time order. Take out: the parts are removed and the rest is joined.")));
        scrub.PropertyChanged += (_, e) =>
        {
            if (e.Property != Avalonia.Controls.Primitives.RangeBase.ValueProperty) return;
            at.Text = $"{Clock(Here())} / {Clock(previewLength)}";
            frameTimer.Stop(); frameTimer.Start();
        };
        frameTimer.Tick += (_, _) => { frameTimer.Stop(); _ = LoadFrame(); };
        splitGroup.Children.Add(Heading(L.T("Pieces")));
        splitGroup.Children.Add(Line(Caption(L.T("A new piece every")), splitMinutes, Caption(L.T("minutes, or at")), splitAt, Caption(L.T("(times like 1:30, 5:00)"))));
        var options = new StackPanel { Margin = new Thickness(4, 4, 0, 0) };
        foreach (var g in new Control[] { cutGroup, splitGroup, pictureGroup, timeGroup, soundGroup, addGroup, pagesGroup }) options.Children.Add(g);
        more.Content = options;
        root.Children.Add(more);

        var go = new Button { Content = L.T("Convert"), Padding = new Thickness(22, 6), Margin = new Thickness(0, 10, 0, 0) };
        go.Classes.Add("accent");
        go.Click += (_, _) => _ = OnConvert();
        root.Children.Add(go);

        // The conversions.
        var jobButtons = Line(new TextBlock { Text = L.T("Conversions"), FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) },
            SmallButton(L.T("Open"), () => { foreach (var j in Picked()) if (j.Output is { } o) LinuxSystem.Open(o); }),
            SmallButton(L.T("Show in Folder"), () => { if (Picked().FirstOrDefault()?.Output is { } o) LinuxSystem.ShowInFolder(o); }),
            SmallButton(L.T("Cancel"), () => { foreach (var j in Picked()) queue.Cancel(j.Id); }),
            SmallButton(L.T("Clear Finished"), () =>
            {
                queue.ClearFinished();
                foreach (var line in jobs.Items.OfType<JobLine>().Where(l => l.Job.State is ConvertState.Done or ConvertState.Failed or ConvertState.Cancelled).ToList())
                    jobs.Items.Remove(line);
            }));
        jobButtons.Margin = new Thickness(0, 14, 0, 6);
        root.Children.Add(jobButtons);
        jobs.DoubleTapped += (_, _) => { if (jobs.SelectedItem is JobLine { Job.Output: { } o }) LinuxSystem.Open(o); };
        root.Children.Add(new Border { Child = jobs, BorderBrush = Ui.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6) });

        Content = new ScrollViewer { Content = root, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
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
        ConvertAction.PdfDelete => L.T("Delete pages"),
        ConvertAction.PdfInsert => L.T("Insert pages"),
        ConvertAction.Combine => job.Options.Format == "docx" ? L.T("Combine into Word") : L.T("Combine into PDF"),
        ConvertAction.Cut => L.T("Cut"),
        ConvertAction.SplitMedia => L.T("Split into pieces"),
        _ => $"→ {Converter.Extension(job.Options.Format).ToUpperInvariant()}{(job.Options.Format == "mp4-hevc" ? " (H.265)" : "")}",
    };

    // ---- files ----

    /// <summary>Adds files (from the download list, a drop or Add Files) and, optionally, picks a format for them.</summary>
    public void AddFiles(IEnumerable<string> paths, string? format = null)
    {
        foreach (var p in paths.Where(File.Exists))
            if (!files.Contains(p)) files.Add(p);
        FilesChanged();
        if (format != null && task.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag is Choice { Action: ConvertAction.Convert } c && c.Format == format) is { } item)
            task.SelectedItem = item;
    }

    /// <summary>Converts the files straight away (the download list's "Convert" menu).</summary>
    public void Start(IReadOnlyList<string> paths, ConvertAction action, string format)
    {
        foreach (var p in paths) Add(new[] { p }, action, new ConvertOptions { Format = format });
    }

    async Task OnBrowse()
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        var picked = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = L.T("Files to convert"), AllowMultiple = true });
        AddFiles(picked.Select(f => f.TryGetLocalPathSafe()).OfType<string>());
    }

    async Task Pick(TextBox box, string name, params string[] patterns)
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        var picked = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType(name) { Patterns = patterns }, new FilePickerFileType(L.T("All files")) { Patterns = new[] { "*" } } },
        });
        if (picked.FirstOrDefault()?.TryGetLocalPathSafe() is { } path) box.Text = path;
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
        // Make smaller: videos, sounds and pictures, PDFs, and Office files whose pictures are in a ZIP (DOCX, XLSX, PPTX, ODT…).
        if (All(ConvertKind.Video, ConvertKind.Audio, ConvertKind.Image, ConvertKind.Pdf, ConvertKind.Document)
            && files.All(f => Converter.KindOf(f) != ConvertKind.Document || Converter.ShrinkableDocuments.Contains(System.IO.Path.GetExtension(f).TrimStart('.'))))
            c.Add(new Choice(L.T("Make smaller (same format)"), ConvertAction.Compress, ""));
        if (All(ConvertKind.Video, ConvertKind.Audio))
        {
            if (files.Count == 1)
            {
                c.Add(new Choice(L.T("Cut: keep or take out parts"), ConvertAction.Cut, ""));
                c.Add(new Choice(L.T("Split into pieces (every few minutes or at times)"), ConvertAction.SplitMedia, ""));
            }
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
            c.Add(new Choice(L.T("Split (per page, every few pages or by ranges)"), ConvertAction.PdfSplit, ""));
            c.Add(new Choice(L.T("Keep only some pages"), ConvertAction.PdfPages, "pdf"));
            c.Add(new Choice(L.T("Delete pages"), ConvertAction.PdfDelete, "pdf"));
            c.Add(new Choice(L.T("Save the pictures inside"), ConvertAction.PdfImages, ""));
        }
        if (files.Count > 1 && All(ConvertKind.Pdf, ConvertKind.Image, ConvertKind.Document))
        {
            if (kinds[0] == ConvertKind.Pdf) c.Add(new Choice(L.T("Insert the other files into the first PDF"), ConvertAction.PdfInsert, "pdf"));
            c.Add(new Choice(L.T("Combine all into one PDF (in the list's order)"), ConvertAction.Combine, "pdf"));
            c.Add(new Choice(L.T("Combine all into one Word document"), ConvertAction.Combine, "docx"));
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
        var editable = media && choice?.Action is ConvertAction.Convert or ConvertAction.Trim or ConvertAction.Compress or ConvertAction.Join or ConvertAction.Frames
            or ConvertAction.Cut or ConvertAction.SplitMedia;
        var pageTask = choice?.Action is ConvertAction.PdfPages or ConvertAction.PdfDelete or ConvertAction.PdfSplit or ConvertAction.PdfInsert;
        pictureGroup.IsVisible = editable && picture && !toSound;
        timeGroup.IsVisible = editable && sound;
        everyLine.IsVisible = choice?.Action == ConvertAction.Frames;
        soundGroup.IsVisible = editable && sound && choice?.Action != ConvertAction.Frames;
        addGroup.IsVisible = editable && picture && !toSound && choice?.Action != ConvertAction.Frames;
        subtitleLine.IsVisible = video;
        pagesGroup.IsVisible = pageTask;
        cutGroup.IsVisible = choice?.Action == ConvertAction.Cut;
        splitGroup.IsVisible = choice?.Action == ConvertAction.SplitMedia;
        splitEveryLine.IsVisible = choice?.Action == ConvertAction.PdfSplit;
        insertLine.IsVisible = choice?.Action == ConvertAction.PdfInsert;
        pagesLine.IsVisible = choice?.Action != ConvertAction.PdfInsert;
        pagesLabel.Text = choice?.Action switch
        {
            ConvertAction.PdfDelete => L.T("Pages to delete"),
            ConvertAction.PdfSplit => L.T("One file per range"),
            _ => L.T("Pages to keep"),
        };
        pagesHint.Text = choice?.Action == ConvertAction.PdfSplit ? L.T("(like 1-3, 4-6, 7-; empty: one page per file)") : L.T("(like 1-3, 5, 8-)");
        if (choice?.Action == ConvertAction.Cut && files.Count == 1) _ = LoadPreview(files[0]);
        deinterlace.IsVisible = video;
        mute.IsVisible = video && !toSound;
        // For "Make smaller" the quality choice says how much smaller (for every kind of file).
        var shrink = choice?.Action == ConvertAction.Compress;
        quality.IsEnabled = media || shrink;
        var names = shrink ? new[] { L.T("Light (best quality)"), L.T("Medium"), L.T("Strong (smallest file)") } : new[] { L.T("Best"), L.T("Balanced"), L.T("Smaller file") };
        for (var i = 0; i < names.Length && i < quality.Items.Count; i++)
            if (quality.Items[i] is ComboBoxItem item) item.Content = names[i];
        more.IsVisible = editable || pageTask;
        if (pageTask || choice?.Action is ConvertAction.Cut or ConvertAction.SplitMedia) more.IsExpanded = true;
        hint.Text = files.Count == 0 ? L.T("Add files to see what they can become.")
            : choice == null ? L.T("These files can't be converted together. Add files of one kind.")
            : shrink && kinds.Any(k => k is ConvertKind.Pdf or ConvertKind.Document)
                ? L.T("Only the pictures inside are made smaller: text, links and layout stay exactly as they are.")
            : choice.Action == ConvertAction.Combine && choice.Format == "docx" ? L.T("Keeps the layout and pictures with LibreOffice (free), if installed; otherwise the text only.")
            : choice.Action == ConvertAction.OfficeToPdf || kinds.Contains(ConvertKind.Document) && files.Any(f => !f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                ? L.T("Office files use LibreOffice (free), if installed.")
            : target == "docx" ? L.T("The text, page by page (the layout is not kept).")
            : target == "xlsx" ? L.T("Text in rows and columns, one sheet per page.")
            : target == "mp4-hevc" ? L.T("About half the size of H.264; plays on recent phones, TVs and computers.")
            : "";
        hint.IsVisible = !string.IsNullOrEmpty(hint.Text);
    }

    // ---- converting ----

    async Task OnConvert()
    {
        if (files.Count == 0 || (task.SelectedItem as ComboBoxItem)?.Tag is not Choice choice) return;
        var owner = TopLevel.GetTopLevel(this) as Window;
        if (choice.Action == ConvertAction.Trim && Time(start.Text) == null && Time(end.Text) == null)
        {
            if (owner != null) await Ui.Message(owner, L.T("Converter"), L.T("Type where the part starts (From) or ends (To), like 1:30."));
            return;
        }
        if (choice.Action is ConvertAction.PdfPages or ConvertAction.PdfDelete && string.IsNullOrWhiteSpace(pages.Text))
        {
            if (owner != null) await Ui.Message(owner, L.T("Converter"), choice.Action == ConvertAction.PdfDelete ? L.T("Type which pages to delete, like 2, 5-7.") : L.T("Type which pages to keep, like 1-3, 5."));
            return;
        }
        if (choice.Action == ConvertAction.Cut && partList.Count == 0 && !await AddPart()) return;  // a From/To typed but not added yet counts
        List<TimeSpan>? splitTimes = null;
        try { splitTimes = Converter.ParseTimes(splitAt.Text); }
        catch (ConvertException e)
        {
            if (choice.Action == ConvertAction.SplitMedia) { if (owner != null) await Ui.Message(owner, L.T("Converter"), e.Message); return; }
        }
        if (choice.Action == ConvertAction.SplitMedia && splitTimes is { Count: 0 } && Seconds(splitMinutes) <= 0)
        {
            if (owner != null) await Ui.Message(owner, L.T("Converter"), L.T("Type how many minutes each piece is, or the times to split at."));
            return;
        }
        var o = new ConvertOptions
        {
            Format = choice.Format,
            Quality = Tag<ConvertQuality>(quality),
            Folder = string.IsNullOrWhiteSpace(folder.Text) ? null : folder.Text.Trim(),
            Pages = pages.Text,
            SplitEvery = choice.Action == ConvertAction.PdfSplit ? Number(splitEvery) : 0,
            InsertAfter = int.TryParse((insertAfter.Text ?? "").Trim(), out var after) && after >= 0 ? after : 0,
            Parts = choice.Action == ConvertAction.Cut ? partList.ToList() : new(),
            RemoveParts = removeParts.IsChecked == true,
            SplitMinutes = Seconds(splitMinutes),
            SplitAt = splitAt.Text,
        };
        if (more.IsVisible)
        {
            if (pictureGroup.IsVisible)
            {
                o.MaxWidth = Tag<int>(size) is > 0 and var w ? w : null;
                o.CropLeft = Number(cropLeft); o.CropTop = Number(cropTop); o.CropRight = Number(cropRight); o.CropBottom = Number(cropBottom);
                o.Rotate = Tag<int>(rotate);
                o.FlipHorizontal = flipH.IsChecked == true; o.FlipVertical = flipV.IsChecked == true;
                o.Grayscale = gray.IsChecked == true; o.Deinterlace = deinterlace.IsChecked == true && deinterlace.IsVisible;
            }
            if (timeGroup.IsVisible)
            {
                if (choice.Action is not ConvertAction.Cut and not ConvertAction.SplitMedia) { o.Start = Time(start.Text); o.End = Time(end.Text); }
                o.Speed = Tag<double>(speed);
                o.FadeIn = Seconds(fadeIn); o.FadeOut = Seconds(fadeOut);
                o.FrameRate = Tag<int>(fps) is > 0 and var f ? f : null;
                o.FrameEvery = Math.Max(0.04, Seconds(every) is > 0 and var s ? s : 1);
            }
            if (soundGroup.IsVisible)
            {
                o.Volume = Tag<int>(volume);
                o.Normalize = normalize.IsChecked == true;
                o.Channels = mono.IsChecked == true ? 1 : null;
                o.Mute = mute.IsChecked == true && mute.IsVisible;
                o.TargetSizeMB = double.TryParse((targetSize.Text ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var mb) && mb > 0 ? mb : null;
            }
            if (addGroup.IsVisible)
            {
                o.WatermarkText = string.IsNullOrWhiteSpace(watermarkText.Text) ? null : watermarkText.Text;
                o.WatermarkImage = string.IsNullOrWhiteSpace(logo.Text) ? null : logo.Text.Trim();
                o.WatermarkCorner = Tag<Corner>(corner);
                if (subtitleLine.IsVisible && !string.IsNullOrWhiteSpace(subtitles.Text))
                {
                    o.Subtitles = subtitles.Text.Trim();
                    o.BurnSubtitles = burn.IsChecked == true;
                }
            }
        }
        if (choice.Action is ConvertAction.Join or ConvertAction.PdfMerge or ConvertAction.ImagesToPdf or ConvertAction.AddSound or ConvertAction.PdfInsert or ConvertAction.Combine)
            Add(files.ToList(), choice.Action, o);
        else
            foreach (var f in files) Add(new[] { f }, choice.Action, o.Clone());
        files.Clear();
        partList.Clear();
        ShowParts();
        FilesChanged();
    }

    // ---- cutting: preview and parts ----

    void MoveFile(int by)
    {
        if (fileList.SelectedItem is not string f) return;
        var i = files.IndexOf(f);
        var j = i + by;
        if (i < 0 || j < 0 || j >= files.Count) return;
        (files[i], files[j]) = (files[j], files[i]);
        FilesChanged();
        fileList.SelectedItem = f;
    }

    TimeSpan Here() => TimeSpan.FromSeconds(Math.Round(scrub.Value, 1));

    void Nudge(double seconds) => scrub.Value = Math.Clamp(scrub.Value + seconds, scrub.Minimum, scrub.Maximum);

    static string Clock(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss\.f", CultureInfo.InvariantCulture) : t.ToString(@"m\:ss\.f", CultureInfo.InvariantCulture);

    async Task<bool> AddPart()
    {
        var from = Time(cutFrom.Text) ?? TimeSpan.Zero;
        var to = Time(cutTo.Text) ?? (previewLength > TimeSpan.Zero ? previewLength : (TimeSpan?)null);
        if (to == null || to <= from)
        {
            if (TopLevel.GetTopLevel(this) is Window owner) await Ui.Message(owner, L.T("Converter"), L.T("Set where the part starts and ends (the end after the start)."));
            return false;
        }
        partList.Add(new MediaPart(from, to.Value));
        cutFrom.Text = cutTo.Text = "";
        ShowParts();
        return true;
    }

    void ShowParts()
    {
        parts.Items.Clear();
        foreach (var p in partList) parts.Items.Add($"{Clock(p.Start)} – {Clock(p.End)}   ({Clock(p.End - p.Start)})");
    }

    /// <summary>The file's length for the slider, and its first picture.</summary>
    async Task LoadPreview(string file)
    {
        if (previewFile == file) return;
        previewFile = file;
        partList.Clear();
        ShowParts();
        preview.Source = null;
        var video = Converter.KindOf(file) == ConvertKind.Video;
        noPicture.Text = video ? L.T("Loading…") : L.T("Sound: use the slider and the times");
        if (FFmpeg.Path is not { } ffmpeg) { noPicture.Text = L.T("The converter's tools are not installed yet"); return; }
        try
        {
            var info = await Converter.ProbeAsync(ffmpeg, file);
            if (previewFile != file) return;
            previewLength = info.Duration ?? TimeSpan.Zero;
            scrub.Maximum = Math.Max(0.1, previewLength.TotalSeconds);
            scrub.Value = 0;
            at.Text = $"0:00.0 / {Clock(previewLength)}";
            if (video) await LoadFrame();
        }
        catch (Exception e) when (e is ConvertException or IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            noPicture.Text = e.Message;
        }
    }

    async Task LoadFrame()
    {
        if (previewFile is not { } file || Converter.KindOf(file) != ConvertKind.Video || FFmpeg.Path is not { } ffmpeg) return;
        frameLoad?.Cancel();
        var cts = frameLoad = new CancellationTokenSource();
        var bytes = await Converter.FrameAsync(ffmpeg, file, Here(), 640, cts.Token);
        if (cts.IsCancellationRequested || previewFile != file) return;
        if (bytes == null) { noPicture.Text = L.T("No picture here"); return; }
        try
        {
            preview.Source = new Avalonia.Media.Imaging.Bitmap(new MemoryStream(bytes));
            noPicture.Text = "";
        }
        catch (Exception e) when (e is not OutOfMemoryException) { noPicture.Text = L.T("No picture here"); }
    }

    void Add(IReadOnlyList<string> inputs, ConvertAction action, ConvertOptions options)
    {
        var job = queue.Add(inputs, action, options);
        if (!jobs.Items.OfType<JobLine>().Any(l => l.Job.Id == job.Id)) jobs.Items.Insert(0, new JobLine(job));
    }

    void Update(ConverterQueue.Job job)
    {
        if (jobs.Items.OfType<JobLine>().FirstOrDefault(l => l.Job.Id == job.Id) is { } line) line.Refresh();
        else jobs.Items.Insert(0, new JobLine(job));
    }

    /// <summary>"90", "1:30" or "1:02:03.5" (hours:minutes:seconds); empty or unreadable = not set.</summary>
    public static TimeSpan? Time(string? text) => Converter.ParseTime(text);

    static int Number(TextBox box) => int.TryParse((box.Text ?? "").Trim(), out var n) && n > 0 ? n : 0;
    static double Seconds(TextBox box) => double.TryParse((box.Text ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : 0;
    static T Tag<T>(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag is T t ? t : default!;

    List<ConverterQueue.Job> Picked() => jobs.SelectedItems?.OfType<JobLine>().Select(l => l.Job).ToList() ?? new();

    // ---- small builders ----

    static ComboBox Combo<T>(params (string Label, T Value)[] items)
    {
        var c = new ComboBox { MinWidth = 100 };
        foreach (var (label, value) in items) c.Items.Add(new ComboBoxItem { Content = label, Tag = value });
        return c;
    }

    static TextBox Small(double width = 56, string? watermark = null) => new() { Width = width, Watermark = watermark };

    static TextBlock Heading(string text) => new() { Text = text, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 2) };

    static TextBlock Caption(string text)
    {
        var t = Ui.Muted(text);
        t.VerticalAlignment = VerticalAlignment.Center;
        return t;
    }

    static WrapPanel Line(params Control[] children)
    {
        var p = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3) };
        foreach (var c in children) { c.VerticalAlignment = VerticalAlignment.Center; c.Margin = new Thickness(0, 2, 8, 2); p.Children.Add(c); }
        return p;
    }

    static Button SmallButton(string text, Action click)
    {
        var b = new Button { Content = text, Padding = new Thickness(12, 4) };
        b.Click += (_, _) => click();
        return b;
    }
}
