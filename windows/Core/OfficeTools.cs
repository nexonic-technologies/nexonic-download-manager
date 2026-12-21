using System.Diagnostics;

namespace Nexonic.Core;

/// <summary>
/// Word, Excel, PowerPoint and OpenDocument files to PDF, offline, with an office suite already on the computer:
/// LibreOffice (free, any system) or, on Windows, Microsoft Office. Nexonic doesn't include one: it's large, and these
/// programs lay out documents exactly as they are meant to look.
/// </summary>
public static class OfficeTools
{
    /// <summary>LibreOffice's program (soffice) when it is installed, else null.</summary>
    public static string? LibreOffice()
    {
        var candidates = new List<string>();
        if (OperatingSystem.IsWindows())
        {
            foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
                if (root.Length > 0) candidates.Add(Path.Combine(root, "LibreOffice", "program", "soffice.exe"));
        }
        else if (OperatingSystem.IsMacOS()) candidates.Add("/Applications/LibreOffice.app/Contents/MacOS/soffice");
        else
        {
            candidates.AddRange(new[] { "/usr/bin/soffice", "/usr/bin/libreoffice", "/usr/local/bin/soffice", "/snap/bin/libreoffice", "/opt/libreoffice/program/soffice" });
            try { candidates.AddRange(Directory.GetDirectories("/opt", "libreoffice*").Select(d => Path.Combine(d, "program", "soffice"))); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            candidates.Add(Path.Combine(dir, OperatingSystem.IsWindows() ? "soffice.exe" : "soffice"));
        return candidates.FirstOrDefault(File.Exists);
    }

    static readonly string[] WordFiles = { ".doc", ".docx", ".odt", ".rtf" };
    static readonly string[] SheetFiles = { ".xls", ".xlsx", ".ods", ".csv" };
    static readonly string[] SlideFiles = { ".ppt", ".pptx", ".odp" };

    public static string ToPdf(string input, string output, CancellationToken ct)
    {
        if (Path.GetExtension(input).Equals(".txt", StringComparison.OrdinalIgnoreCase)) return PdfTools.TextToPdf(input, output, ct);
        var work = Path.Combine(Path.GetTempPath(), "nexonic-office-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            string made;
            if (LibreOffice() is { } soffice) made = WithLibreOffice(soffice, input, work, ct);
            else if (OperatingSystem.IsWindows()) made = WithMicrosoftOffice(input, Path.Combine(work, "out.pdf"), ct);
            else throw new ConvertException("To turn Office files into PDF, install LibreOffice (free) and try again");
            var temp = Path.Combine(Path.GetDirectoryName(output)!, $".{Path.GetFileName(output)}.converting-{Guid.NewGuid():N}");
            File.Move(made, temp);
            var final = File.Exists(output) ? Converter.OutputPath(output, "pdf") : output;
            File.Move(temp, final);
            return final;
        }
        finally { try { Directory.Delete(work, true); } catch { } }
    }

    /// <summary>
    /// A PDF as a Word document that keeps its layout and pictures, with LibreOffice (its PDF import) or Microsoft Word;
    /// null when neither is installed or it fails (the caller then saves the text only).
    /// </summary>
    public static string? PdfToWord(string pdf, string output, CancellationToken ct)
    {
        var work = Path.Combine(Path.GetTempPath(), "nexonic-office-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            string? made = null;
            try
            {
                if (LibreOffice() is { } soffice) made = WithLibreOffice(soffice, pdf, work, ct, "docx:MS Word 2007 XML", "writer_pdf_import");
                else if (OperatingSystem.IsWindows()) made = WordFromPdf(pdf, Path.Combine(work, "out.docx"), ct);
            }
            catch (ConvertException) { made = null; }
            if (made == null) return null;
            var temp = Path.Combine(Path.GetDirectoryName(output)!, $".{Path.GetFileName(output)}.converting-{Guid.NewGuid():N}");
            File.Move(made, temp);
            var final = File.Exists(output) ? Converter.OutputPath(output, "docx") : output;
            File.Move(temp, final);
            return final;
        }
        finally { try { Directory.Delete(work, true); } catch { } }
    }

    /// <summary>Microsoft Word opens the PDF (it converts it to a document) and saves it as DOCX.</summary>
    static string? WordFromPdf(string pdf, string docx, CancellationToken ct)
    {
        var type = Type.GetTypeFromProgID("Word.Application");
        if (type == null) return null;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            dynamic? word = null;
            try
            {
                word = Activator.CreateInstance(type)!;
                word.Visible = false;
                word.DisplayAlerts = 0;
                word.AutomationSecurity = 3;  // msoAutomationSecurityForceDisable: macros in the file never run
                var doc = word.Documents.Open(pdf, false, true);  // FileName, ConfirmConversions, ReadOnly
                doc.SaveAs2(docx, 16);                            // wdFormatDocumentDefault
                doc.Close(false);
            }
            catch (Exception e) { failure = e; }
            finally { try { word?.Quit(); } catch { } }
        });
        if (OperatingSystem.IsWindows()) thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        while (!thread.Join(200)) ct.ThrowIfCancellationRequested();
        return failure == null && File.Exists(docx) ? docx : null;
    }

    /// <summary>LibreOffice without a window, with its own settings folder so an open LibreOffice doesn't get in the way.</summary>
    static string WithLibreOffice(string soffice, string input, string work, CancellationToken ct, string to = "pdf", string? filter = null)
    {
        var copy = Path.Combine(work, "in" + Path.GetExtension(input).ToLowerInvariant());  // a plain name: no surprises in its options
        File.Copy(input, copy);
        var psi = new ProcessStartInfo(soffice) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = work };
        var args = new List<string> { "--headless", "--norestore", "--nolockcheck", "--nodefault", "--nologo",
            "-env:UserInstallation=" + new Uri(Path.Combine(work, "profile")).AbsoluteUri };
        if (filter != null) args.Add("--infilter=" + filter);
        args.AddRange(new[] { "--convert-to", to, "--outdir", Path.Combine(work, "out"), copy });
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new ConvertException("LibreOffice could not start");
        using (ct.Register(() => { try { p.Kill(true); } catch { } }))
        {
            var err = p.StandardError.ReadToEndAsync(CancellationToken.None);
            p.StandardOutput.ReadToEnd();
            if (!p.WaitForExit(TimeSpan.FromMinutes(10))) { try { p.Kill(true); } catch { } throw new ConvertException("LibreOffice took too long"); }
            ct.ThrowIfCancellationRequested();
            var pdf = Path.Combine(work, "out", "in." + to.Split(':')[0]);
            if (p.ExitCode != 0 || !File.Exists(pdf))
                throw new ConvertException("LibreOffice could not convert this file" + (err.Result.Trim().Length > 0 ? ": " + err.Result.Trim().Split('\n')[^1] : ""));
            return pdf;
        }
    }

    /// <summary>Microsoft Word, Excel or PowerPoint, opened read-only and hidden, saving as PDF.</summary>
    static string WithMicrosoftOffice(string input, string pdf, CancellationToken ct)
    {
        var ext = Path.GetExtension(input).ToLowerInvariant();
        var app = WordFiles.Contains(ext) ? "Word.Application" : SheetFiles.Contains(ext) ? "Excel.Application" : SlideFiles.Contains(ext) ? "PowerPoint.Application" : null;
        var type = app == null ? null : Type.GetTypeFromProgID(app);
        if (type == null) throw new ConvertException("To turn Office files into PDF, install LibreOffice (free) or Microsoft Office and try again");
        Exception? failure = null;
        // Office's automation runs on a single-threaded apartment.
        var thread = new Thread(() =>
        {
            dynamic? office = null;
            try
            {
                office = Activator.CreateInstance(type)!;
                switch (app)
                {
                    case "Word.Application":
                        office.Visible = false;
                        office.DisplayAlerts = 0;
                        office.AutomationSecurity = 3;  // macros in the file never run
                        var doc = office.Documents.Open(input, false, true);  // FileName, ConfirmConversions, ReadOnly
                        doc.ExportAsFixedFormat(pdf, 17);                     // wdExportFormatPDF
                        doc.Close(false);
                        break;
                    case "Excel.Application":
                        office.Visible = false;
                        office.DisplayAlerts = false;
                        office.AutomationSecurity = 3;  // macros in the file never run
                        var book = office.Workbooks.Open(input, 0, true);      // FileName, UpdateLinks, ReadOnly
                        book.ExportAsFixedFormat(0, pdf);                     // xlTypePDF
                        book.Close(false);
                        break;
                    default:
                        office.AutomationSecurity = 3;  // macros in the file never run
                        var show = office.Presentations.Open(input, -1, 0, 0);  // ReadOnly, Untitled, WithWindow (off)
                        show.SaveAs(pdf, 32);                                   // ppSaveAsPDF
                        show.Close();
                        break;
                }
            }
            catch (Exception e) { failure = e; }
            finally { try { office?.Quit(); } catch { } }
        });
        if (OperatingSystem.IsWindows()) thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        while (!thread.Join(200)) ct.ThrowIfCancellationRequested();
        if (failure != null || !File.Exists(pdf))
            throw new ConvertException("Microsoft Office could not convert this file" + (failure != null ? ": " + failure.Message : ""));
        return pdf;
    }
}
