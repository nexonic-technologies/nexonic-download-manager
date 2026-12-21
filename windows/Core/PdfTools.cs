using System.IO.Compression;
using System.Security;
using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using UglyToad.PdfPig.Writer;

namespace Nexonic.Core;

/// <summary>
/// The Converter's PDF tools, with a managed PDF library (PdfPig, Apache-2.0): merge, split and pick pages of PDFs, save
/// a PDF's text (plain, or as a Word document), its tables as an Excel sheet and its pictures, and put pictures into a
/// PDF. Office files to PDF go to OfficeTools. Like every conversion, the result is written under a temporary name first
/// and never replaces an existing file.
/// </summary>
static class PdfTools
{
    public static string Run(ConvertAction action, IReadOnlyList<string> inputs, ConvertOptions o, string output, string? ffmpeg,
        Action<double>? progress, CancellationToken ct)
    {
        // The PDF reader walks nested content with recursion; a crafted file nested very deeply could overflow a normal
        // thread's stack (which ends the app: no catch can stop it). The work runs on a thread with a large stack.
        string? result = null;
        System.Runtime.ExceptionServices.ExceptionDispatchInfo? failure = null;
        var worker = new Thread(() =>
        {
            try { result = RunTask(action, inputs, o, output, ffmpeg, progress, ct); }
            catch (Exception e) { failure = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e); }
        }, 256 * 1024 * 1024) { IsBackground = true, Name = "PDF task" };
        if (OperatingSystem.IsWindows()) worker.SetApartmentState(ApartmentState.STA); // Office conversion uses COM
        worker.Start();
        worker.Join();
        failure?.Throw();
        return result!;
    }

    static string RunTask(ConvertAction action, IReadOnlyList<string> inputs, ConvertOptions o, string output, string? ffmpeg,
        Action<double>? progress, CancellationToken ct)
    {
        return action switch
        {
            ConvertAction.PdfMerge => Merge(inputs, output, ct),
            ConvertAction.PdfToText => Text(inputs[0], output, progress, ct),
            ConvertAction.ImagesToPdf => FromImages(inputs, output, ffmpeg, progress, ct),
            ConvertAction.PdfImages => Pictures(inputs[0], output, progress, ct),
            ConvertAction.PdfSplit => Split(inputs[0], o, output, progress, ct),
            ConvertAction.PdfDelete => Delete(inputs[0], o.Pages, output, ct),
            ConvertAction.PdfInsert => Insert(inputs, o.InsertAfter, output, ffmpeg, progress, ct),
            ConvertAction.Combine => Combine(inputs, o.Format, output, ffmpeg, progress, ct),
            ConvertAction.PdfPages => Pages(inputs[0], o.Pages, output, ct),
            ConvertAction.PdfToWord => Word(inputs[0], output, progress, ct),
            ConvertAction.PdfToExcel => Excel(inputs[0], output, progress, ct),
            ConvertAction.OfficeToPdf => OfficeTools.ToPdf(inputs[0], output, ct),
            _ => throw new ConvertException("Not a PDF task"),
        };
    }

    /// <summary>Fills a temporary folder next to the result; renamed only when complete.</summary>
    static string SaveFolder(string output, Func<string, int> fill)
    {
        var temp = Path.Combine(Path.GetDirectoryName(output)!, $".{Path.GetFileName(output)}.converting-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(temp);
            fill(temp);
            var final = Converter.MoveToFreeName(temp, () => File.Exists(output) || Directory.Exists(output) ? Converter.OutputPath(output, "") : output);
            return final;
        }
        finally { try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch { } }
    }

    static PdfDocument Open(string input, string what)
    {
        try { return PdfDocument.Open(input); }
        catch (Exception e) when (e is not OperationCanceledException and not IOException)
        {
            throw new ConvertException($"{Path.GetFileName(input)} can't be read as a PDF{(what.Length > 0 ? " " + what : "")}: {e.Message}");
        }
    }

    /// <summary>
    /// The PDF in pieces, in a new folder: one page per file ("name - page 1.pdf"…), every n pages, or one file per range
    /// ("name - pages 1-3.pdf"…).
    /// </summary>
    static string Split(string input, ConvertOptions o, string output, Action<double>? progress, CancellationToken ct)
    {
        using var pdf = Open(input, "");
        var count = pdf.NumberOfPages;
        var groups = Converter.ParseRanges(o.Pages, o.SplitEvery, count);
        if (count < 2 && groups.Count < 2) throw new ConvertException("This PDF has only one page");
        var stem = Path.GetFileNameWithoutExtension(input);
        return SaveFolder(output, folder =>
        {
            for (var i = 0; i < groups.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                using var b = new PdfDocumentBuilder();
                foreach (var n in groups[i]) b.AddPage(pdf, n);
                var g = groups[i];
                var name = g.Count == 1 ? $"{stem} - page {g[0]}.pdf"
                    : g.Zip(g.Skip(1)).All(z => z.Second == z.First + 1) ? $"{stem} - pages {g[0]}-{g[^1]}.pdf" : $"{stem} - part {i + 1}.pdf";
                File.WriteAllBytes(Path.Combine(folder, name), b.Build());
                progress?.Invoke((i + 1) / (double)groups.Count);
            }
            return groups.Count;
        });
    }

    /// <summary>The PDF without the chosen pages.</summary>
    static string Delete(string input, string? pages, string output, CancellationToken ct)
    {
        using var pdf = Open(input, "");
        var count = pdf.NumberOfPages;
        if (string.IsNullOrWhiteSpace(pages)) throw new ConvertException("Type which pages to delete, like 2, 5-7");
        var gone = Converter.ParsePages(pages, count).ToHashSet();
        if (gone.Count >= count) throw new ConvertException("That would delete every page");
        using var b = new PdfDocumentBuilder();
        for (var n = 1; n <= count; n++) { ct.ThrowIfCancellationRequested(); if (!gone.Contains(n)) b.AddPage(pdf, n); }
        var bytes = b.Build();
        return Save(output, s => s.Write(bytes));
    }

    /// <summary>The first PDF with the other files (each made into PDF pages first) put in after page "after".</summary>
    static string Insert(IReadOnlyList<string> inputs, int after, string output, string? ffmpeg, Action<double>? progress, CancellationToken ct)
    {
        if (inputs.Count < 2) throw new ConvertException("Add the PDF first, then the files to put into it");
        if (Converter.KindOf(inputs[0]) != ConvertKind.Pdf) throw new ConvertException("The first file must be the PDF the pages go into");
        var work = Work();
        try
        {
            var parts = new List<string>();
            for (var i = 1; i < inputs.Count; i++) { parts.Add(AsPdf(inputs[i], work, ffmpeg, ct)); progress?.Invoke(i / (double)inputs.Count * 0.8); }
            using var main = Open(inputs[0], "");
            var count = main.NumberOfPages;
            if (after < 0 || after > count) throw new ConvertException($"Page {after}: this PDF has {count} pages (0 puts them before the first page)");
            var opened = parts.Select(p => Open(p, "")).ToList();
            try
            {
                using var b = new PdfDocumentBuilder();
                for (var n = 1; n <= after; n++) b.AddPage(main, n);
                foreach (var d in opened) for (var n = 1; n <= d.NumberOfPages; n++) { ct.ThrowIfCancellationRequested(); b.AddPage(d, n); }
                for (var n = after + 1; n <= count; n++) b.AddPage(main, n);
                var bytes = b.Build();
                progress?.Invoke(1);
                return Save(output, s => s.Write(bytes));
            }
            finally { foreach (var d in opened) d.Dispose(); }
        }
        finally { try { Directory.Delete(work, true); } catch { } }
    }

    /// <summary>Every file, in order, as PDF pages in one PDF; or, for "docx", that PDF made into a Word document.</summary>
    static string Combine(IReadOnlyList<string> inputs, string format, string output, string? ffmpeg, Action<double>? progress, CancellationToken ct)
    {
        if (inputs.Count < 2) throw new ConvertException("Add at least two files to combine");
        var work = Work();
        try
        {
            var parts = new List<string>();
            for (var i = 0; i < inputs.Count; i++) { parts.Add(AsPdf(inputs[i], work, ffmpeg, ct)); progress?.Invoke((i + 1) / (double)inputs.Count * 0.85); }
            var pdf = Path.Combine(work, "combined.pdf");
            try { using (var f = File.Create(pdf)) PdfMerger.Merge(f, parts.ToArray()); }
            catch (Exception e) when (e is not ConvertException and not OperationCanceledException and not IOException)
            {
                throw new ConvertException($"The files could not be combined: {e.Message}");
            }
            ct.ThrowIfCancellationRequested();
            if (!format.Equals("docx", StringComparison.OrdinalIgnoreCase)) return Save(output, s => { using var f = File.OpenRead(pdf); f.CopyTo(s); });
            // Word keeps the layout and pictures when LibreOffice or Microsoft Word can open PDFs; else the text, page by page.
            return OfficeTools.PdfToWord(pdf, output, ct) ?? Word(pdf, output, null, ct);
        }
        finally { try { Directory.Delete(work, true); } catch { } }
    }

    static string Work()
    {
        var work = Path.Combine(Path.GetTempPath(), "nexonic-pdf-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        return work;
    }

    /// <summary>A file as a PDF in the working folder (a PDF as it is): pictures one per page, text on A4 pages, Office files through OfficeTools.</summary>
    static string AsPdf(string input, string work, string? ffmpeg, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var target = Path.Combine(work, $"{Guid.NewGuid():N}.pdf");
        switch (Converter.KindOf(input))
        {
            case ConvertKind.Pdf: return input;
            case ConvertKind.Image: return FromImages(new[] { input }, target, ffmpeg, null, ct);
            case ConvertKind.Document when Path.GetExtension(input).Equals(".txt", StringComparison.OrdinalIgnoreCase): return TextToPdf(input, target, ct);
            case ConvertKind.Document: return OfficeTools.ToPdf(input, target, ct);
            default: throw new ConvertException($"{Path.GetFileName(input)} can't be put into a PDF (PDFs, pictures, text and Office files can)");
        }
    }

    /// <summary>A text file on A4 pages, in a system font (so most languages show), long lines wrapped.</summary>
    internal static string TextToPdf(string input, string output, CancellationToken ct)
    {
        var text = File.ReadAllText(input).Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", "    ");
        using var b = new PdfDocumentBuilder();
        PdfDocumentBuilder.AddedFont? font = null;
        var standard = false;
        if (Converter.FindFont() is { } path)
            try { font = b.AddTrueTypeFont(File.ReadAllBytes(path)); } catch (Exception e) when (e is not OperationCanceledException) { }
        if (font == null) { font = b.AddStandard14Font(UglyToad.PdfPig.Fonts.Standard14Fonts.Standard14Font.Helvetica); standard = true; }
        const double width = 595, height = 842, margin = 56, size = 11, leading = 15;
        PdfPageBuilder? page = null;
        var y = 0.0;
        string Safe(string line) => standard ? new string(line.Select(c => c < 127 ? c : '?').ToArray()) : line;
        double Measure(string t)
        {
            if (t.Length == 0 || page == null) return 0;
            var letters = page.MeasureText(t, size, new PdfPoint(0, 0), font);
            return letters.Count == 0 ? 0 : letters[^1].EndBaseLine.X - letters[0].StartBaseLine.X;
        }
        void NewPage() { page = b.AddPage(width, height); y = height - margin - size; }
        void Write(string line)
        {
            if (page == null || y < margin) NewPage();
            if (line.Length > 0)
                try { page!.AddText(line, size, new PdfPoint(margin, y), font); }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // A character the font has no shape for: shown as "?".
                    var plain = new string(line.Select(c => c < 127 ? c : '?').ToArray());
                    try { page!.AddText(plain, size, new PdfPoint(margin, y), font); } catch (Exception x) when (x is not OperationCanceledException) { }
                }
            y -= leading;
        }
        NewPage();
        foreach (var raw in text.Split('\n'))
        {
            ct.ThrowIfCancellationRequested();
            var line = Safe(raw.TrimEnd());
            var room = width - 2 * margin;
            while (line.Length > 0 && Measure(line) > room)
            {
                // The longest start of the line that fits, broken at a space when there is one.
                int lo = 1, hi = line.Length;
                while (lo < hi) { var mid = (lo + hi + 1) / 2; if (Measure(line[..mid]) <= room) lo = mid; else hi = mid - 1; }
                var cut = line.LastIndexOf(' ', Math.Max(0, lo - 1), lo);
                if (cut <= 0) cut = lo;
                Write(line[..cut].TrimEnd());
                line = line[cut..].TrimStart();
            }
            Write(line);
        }
        var bytes = b.Build();
        return Save(output, s => s.Write(bytes));
    }

    /// <summary>The chosen pages, in the order typed, as a new PDF.</summary>
    static string Pages(string input, string? pages, string output, CancellationToken ct)
    {
        using var pdf = Open(input, "");
        var wanted = Converter.ParsePages(pages, pdf.NumberOfPages);
        using var b = new PdfDocumentBuilder();
        foreach (var n in wanted) { ct.ThrowIfCancellationRequested(); b.AddPage(pdf, n); }
        var bytes = b.Build();
        return Save(output, s => s.Write(bytes));
    }

    // ---- Word and Excel (Office Open XML, written directly: a few XML files in a ZIP) ----

    static string Xml(string text)
    {
        // Characters XML can't hold (most control characters) are left out.
        var clean = new StringBuilder(text.Length);
        foreach (var c in text) if (c is '\t' or '\n' or '\r' || c >= ' ' && c != '\uFFFE' && c != '\uFFFF') clean.Append(c);
        return SecurityElement.Escape(clean.ToString());
    }

    static void Entry(ZipArchive zip, string name, string content)
    {
        using var w = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
        w.Write(content);
    }

    /// <summary>The PDF's text as a Word document: each line a paragraph, each PDF page on a new page.</summary>
    static string Word(string input, string output, Action<double>? progress, CancellationToken ct)
    {
        var body = new StringBuilder();
        var any = false;
        using (var pdf = Open(input, ""))
        {
            var count = pdf.NumberOfPages;
            var n = 0;
            foreach (var page in pdf.GetPages())
            {
                ct.ThrowIfCancellationRequested();
                if (n++ > 0) body.Append("<w:p><w:r><w:br w:type=\"page\"/></w:r></w:p>");
                foreach (var line in ContentOrderTextExtractor.GetText(page, true).Replace("\r\n", "\n").Split('\n'))
                {
                    any |= line.Trim().Length > 0;
                    body.Append(line.Trim().Length == 0 ? "<w:p/>" : $"<w:p><w:r><w:t xml:space=\"preserve\">{Xml(line.TrimEnd())}</w:t></w:r></w:p>");
                }
                progress?.Invoke(n / (double)Math.Max(1, count));
            }
        }
        if (!any) throw new ConvertException("This PDF has no text (it may be scanned pictures)");
        return Save(output, s =>
        {
            using var zip = new ZipArchive(s, ZipArchiveMode.Create, true);
            Entry(zip, "[Content_Types].xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/></Types>");
            Entry(zip, "_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/></Relationships>");
            Entry(zip, "word/document.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>"
                + body + "<w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/><w:pgMar w:top=\"1134\" w:right=\"1134\" w:bottom=\"1134\" w:left=\"1134\" w:header=\"709\" w:footer=\"709\" w:gutter=\"0\"/></w:sectPr></w:body></w:document>");
        });
    }

    /// <summary>
    /// The words of a page in rows and columns: words on the same line (by height) form a row, and a gap wider than
    /// about two letters starts a new cell. Works for tables made of text (most exported reports and statements).
    /// </summary>
    public static List<List<string>> Rows(IEnumerable<(string Text, double Left, double Right, double Bottom, double Top)> words)
    {
        var list = words.Where(w => w.Text.Trim().Length > 0).OrderByDescending(w => (w.Top + w.Bottom) / 2).ToList();
        var rows = new List<List<(string Text, double Left, double Right, double Bottom, double Top)>>();
        foreach (var w in list)
        {
            var h = Math.Max(1, w.Top - w.Bottom);
            var mid = (w.Top + w.Bottom) / 2;
            var row = rows.LastOrDefault();
            if (row != null && Math.Abs(row.Average(x => (x.Top + x.Bottom) / 2) - mid) < h * 0.5) row.Add(w);
            else rows.Add(new() { w });
        }
        var table = new List<List<string>>();
        foreach (var row in rows)
        {
            var cells = new List<string>();
            var cell = new StringBuilder();
            double? right = null;
            foreach (var w in row.OrderBy(x => x.Left))
            {
                var letter = Math.Max(1, (w.Right - w.Left) / Math.Max(1, w.Text.Length));
                if (right is { } r && w.Left - r > letter * 2.2) { cells.Add(cell.ToString()); cell.Clear(); }
                if (cell.Length > 0) cell.Append(' ');
                cell.Append(w.Text);
                right = w.Right;
            }
            cells.Add(cell.ToString());
            table.Add(cells);
        }
        return table;
    }

    static string Column(int i) { var s = ""; for (i++; i > 0; i = (i - 1) / 26) s = (char)('A' + (i - 1) % 26) + s; return s; }

    /// <summary>The PDF's tables as an Excel workbook: one sheet per page (up to 200 pages, else one sheet), numbers as numbers.</summary>
    static string Excel(string input, string output, Action<double>? progress, CancellationToken ct)
    {
        var sheets = new List<List<List<string>>>();
        using (var pdf = Open(input, ""))
        {
            var count = pdf.NumberOfPages;
            var n = 0;
            foreach (var page in pdf.GetPages())
            {
                ct.ThrowIfCancellationRequested();
                sheets.Add(Rows(page.GetWords().Select(w => (w.Text, w.BoundingBox.Left, w.BoundingBox.Right, w.BoundingBox.Bottom, w.BoundingBox.Top))));
                progress?.Invoke(++n / (double)Math.Max(1, count));
            }
        }
        if (sheets.All(s => s.Count == 0)) throw new ConvertException("This PDF has no text (it may be scanned pictures)");
        if (sheets.Count > 200) sheets = new() { sheets.SelectMany(s => s.Append(new List<string>())).ToList() };
        return Save(output, s =>
        {
            using var zip = new ZipArchive(s, ZipArchiveMode.Create, true);
            var overrides = string.Concat(sheets.Select((_, i) => $"<Override PartName=\"/xl/worksheets/sheet{i + 1}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>"));
            Entry(zip, "[Content_Types].xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" + overrides + "</Types>");
            Entry(zip, "_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
            Entry(zip, "xl/workbook.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets>"
                + string.Concat(sheets.Select((_, i) => $"<sheet name=\"{(sheets.Count == 1 ? "Pages" : $"Page {i + 1}")}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>")) + "</sheets></workbook>");
            Entry(zip, "xl/_rels/workbook.xml.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
                + string.Concat(sheets.Select((_, i) => $"<Relationship Id=\"rId{i + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>")) + "</Relationships>");
            for (var i = 0; i < sheets.Count; i++)
            {
                var x = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>");
                for (var r = 0; r < sheets[i].Count; r++)
                {
                    x.Append($"<row r=\"{r + 1}\">");
                    for (var c = 0; c < sheets[i][r].Count; c++)
                    {
                        var v = sheets[i][r][c];
                        if (v.Length == 0) continue;
                        var at = Column(c) + (r + 1);
                        if (double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d)
                            && double.IsFinite(d) && !(v.Length > 1 && v[0] == '0' && v[1] != '.'))  // "007" stays text
                            x.Append($"<c r=\"{at}\"><v>{d.ToString(System.Globalization.CultureInfo.InvariantCulture)}</v></c>");
                        else
                            x.Append($"<c r=\"{at}\" t=\"inlineStr\"><is><t xml:space=\"preserve\">{Xml(v)}</t></is></c>");
                    }
                    x.Append("</row>");
                }
                x.Append("</sheetData></worksheet>");
                Entry(zip, $"xl/worksheets/sheet{i + 1}.xml", x.ToString());
            }
        });
    }

    /// <summary>Writes through a temporary file next to the result; renamed only when complete.</summary>
    internal static string Save(string output, Action<Stream> write)
    {
        var temp = Path.Combine(Path.GetDirectoryName(output)!, $".{Path.GetFileName(output)}.converting-{Guid.NewGuid():N}");
        try
        {
            using (var f = new FileStream(temp, FileMode.CreateNew, FileAccess.Write)) write(f);
            var final = Converter.MoveToFreeName(temp, () => File.Exists(output) ? Converter.OutputPath(output, Path.GetExtension(output)) : output);
            return final;
        }
        finally { try { if (File.Exists(temp)) File.Delete(temp); } catch { } }
    }

    static string Merge(IReadOnlyList<string> inputs, string output, CancellationToken ct)
    {
        if (inputs.Count < 2) throw new ConvertException("Choose at least two PDFs to merge");
        ct.ThrowIfCancellationRequested();
        try { return Save(output, s => PdfMerger.Merge(s, inputs.ToArray())); }
        catch (Exception e) when (e is not ConvertException and not OperationCanceledException and not IOException)
        {
            throw new ConvertException($"The PDFs could not be merged: {e.Message}");
        }
    }

    static string Text(string input, string output, Action<double>? progress, CancellationToken ct)
    {
        var text = new StringBuilder();
        try
        {
            using var pdf = PdfDocument.Open(input);
            var count = pdf.NumberOfPages;
            var n = 0;
            foreach (var page in pdf.GetPages())
            {
                ct.ThrowIfCancellationRequested();
                if (n > 0) text.Append("\n\n");
                text.Append(ContentOrderTextExtractor.GetText(page, true).TrimEnd());
                progress?.Invoke(++n / (double)Math.Max(1, count));
            }
        }
        catch (Exception e) when (e is not OperationCanceledException and not ConvertException)
        {
            throw new ConvertException($"The PDF's text could not be read: {e.Message}");
        }
        if (text.ToString().Trim().Length == 0) throw new ConvertException("This PDF has no text (it may be scanned pictures)");
        return Save(output, s => { using var w = new StreamWriter(s, new UTF8Encoding(false)); w.Write(text.ToString()); });
    }

    static string FromImages(IReadOnlyList<string> inputs, string output, string? ffmpeg, Action<double>? progress, CancellationToken ct)
    {
        using var builder = new PdfDocumentBuilder();
        var scratch = new List<string>();
        try
        {
            for (var i = 0; i < inputs.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var (bytes, jpeg) = Picture(inputs[i], ffmpeg, scratch, ct);
                var (w, h) = Size(bytes, jpeg) ?? throw new ConvertException($"{Path.GetFileName(inputs[i])} is not a picture that can be read");
                // One page per picture at its own size (96 pixels per inch).
                var pw = w * 72.0 / 96; var ph = h * 72.0 / 96;
                var page = builder.AddPage(pw, ph);
                var area = new PdfRectangle(0, 0, pw, ph);
                if (jpeg) page.AddJpeg(bytes, area); else page.AddPng(bytes, area);
                progress?.Invoke((i + 1) / (double)inputs.Count);
            }
            var pdf = builder.Build();
            return Save(output, s => s.Write(pdf));
        }
        finally { foreach (var f in scratch) try { File.Delete(f); } catch { } }
    }

    /// <summary>A JPEG or PNG as it is; any other picture (WebP, BMP, GIF, TIFF…) turned into PNG first with ffmpeg.</summary>
    static (byte[] Bytes, bool Jpeg) Picture(string path, string? ffmpeg, List<string> scratch, CancellationToken ct)
    {
        var bytes = File.ReadAllBytes(path);
        if (IsJpeg(bytes)) return (bytes, true);
        if (IsPng(bytes)) return (bytes, false);
        if (string.IsNullOrEmpty(ffmpeg)) throw new ConvertException($"{Path.GetFileName(path)}: only JPG and PNG pictures can be added without the converter's tools");
        var png = Path.Combine(Path.GetTempPath(), $"nexonic-{Guid.NewGuid():N}.png");
        scratch.Add(png);
        var info = new MediaInfo(null, null, null, 0, 0);
        var args = Converter.FfmpegArguments(ConvertAction.Convert, new[] { path }, png, new ConvertOptions(), new Converter.Encoders(Array.Empty<string>()), new[] { info });
        var psi = new System.Diagnostics.ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = System.Diagnostics.Process.Start(psi)!;
        using (ct.Register(() => { try { p.Kill(true); } catch { } }))
        {
            p.StandardOutput.ReadToEnd();
            p.StandardError.ReadToEnd();
            p.WaitForExit();
        }
        ct.ThrowIfCancellationRequested();
        if (p.ExitCode != 0 || !File.Exists(png)) throw new ConvertException($"{Path.GetFileName(path)} is not a picture that can be read");
        return (File.ReadAllBytes(png), false);
    }

    static bool IsJpeg(byte[] b) => b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF;
    static bool IsPng(byte[] b) => b.Length > 24 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47;

    /// <summary>Picture size in pixels from a PNG's header or a JPEG's frame marker.</summary>
    internal static (int W, int H)? Size(byte[] b, bool jpeg)
    {
        if (!jpeg)
            return IsPng(b) ? ((b[16] << 24) | (b[17] << 16) | (b[18] << 8) | b[19], (b[20] << 24) | (b[21] << 16) | (b[22] << 8) | b[23]) : null;
        for (var i = 2; i + 9 < b.Length;)
        {
            if (b[i] != 0xFF) { i++; continue; }
            var marker = b[i + 1];
            if (marker is 0xD8 or 0x01 || marker is >= 0xD0 and <= 0xD7) { i += 2; continue; }
            var length = (b[i + 2] << 8) | b[i + 3];
            // Start-of-frame markers (C0–CF, except DHT C4, JPG C8 and DAC CC) hold the size.
            if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
                return ((b[i + 7] << 8) | b[i + 8], (b[i + 5] << 8) | b[i + 6]);
            i += 2 + length;
        }
        return null;
    }

    /// <summary>Saves each picture inside the PDF (as PNG, or JPEG when it is stored as one) into a new folder.</summary>
    static string Pictures(string input, string output, Action<double>? progress, CancellationToken ct)
    {
        try
        {
            return SaveFolder(output, folder => PicturesInto(input, folder, progress, ct));
        }
        catch (Exception e) when (e is not OperationCanceledException and not ConvertException and not IOException)
        {
            throw new ConvertException($"The PDF's pictures could not be read: {e.Message}");
        }
    }

    static int PicturesInto(string input, string folder, Action<double>? progress, CancellationToken ct)
    {
        var saved = 0;
        {
            using var pdf = PdfDocument.Open(input);
            var count = pdf.NumberOfPages;
            var pageNumber = 0;
            foreach (var page in pdf.GetPages())
            {
                ct.ThrowIfCancellationRequested();
                pageNumber++;
                var index = 0;
                foreach (var image in page.GetImages())
                {
                    index++;
                    byte[]? data = null; var ext = "png";
                    var raw = image.RawMemory.ToArray();
                    if (IsJpeg(raw)) { data = raw; ext = "jpg"; }
                    else if (image.TryGetPng(out var png)) data = png;
                    if (data == null) continue;
                    File.WriteAllBytes(Path.Combine(folder, $"page {pageNumber} picture {index}.{ext}"), data);
                    saved++;
                }
                progress?.Invoke(pageNumber / (double)Math.Max(1, count));
            }
        }
        if (saved == 0) throw new ConvertException("This PDF has no pictures that can be saved");
        return saved;
    }
}
