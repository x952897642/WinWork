using System;
using System.IO;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using OCRTools_App.Models;
using OCRTools_App.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace OCRTools_App.Windows;

public sealed partial class RichTextEditorWindow : Window
{
    private string _documentTitle = string.Empty;

    public RichTextEditorWindow(RichTextEditorArgs args)
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        _documentTitle = args.Title;
        AppTitleBar.Title = string.IsNullOrWhiteSpace(args.Title)
            ? AppResources.Get("RichEditor_WindowTitle")
            : $"{AppResources.Get("RichEditor_WindowTitle")} — {args.Title}";

        AppWindow.Resize(new SizeInt32(900, 680));
        CenterWindow();

        AppSettings.Current.ApplyThemeToRoot(RootGrid);
        ApplyLocalization();

        // RichEditBox 必须等自身 Loaded 后才能操作 Document，否则为 null
        Editor.Loaded += (_, _) =>
        {
            if (!string.IsNullOrEmpty(args.InitialText))
            {
                Editor.Document.SetText(TextSetOptions.None, args.InitialText);
            }
            UpdateWordCount();
            Editor.Focus(FocusState.Programmatic);
        };
    }

    private void ApplyLocalization()
    {
        BoldButton.Label = AppResources.Get("RichEditor_Bold");
        ItalicButton.Label = AppResources.Get("RichEditor_Italic");
        UnderlineButton.Label = AppResources.Get("RichEditor_Underline");
        AlignLeftButton.Label = AppResources.Get("RichEditor_AlignLeft");
        AlignCenterButton.Label = AppResources.Get("RichEditor_AlignCenter");
        AlignRightButton.Label = AppResources.Get("RichEditor_AlignRight");
        UndoButton.Label = AppResources.Get("RichEditor_Undo");
        RedoButton.Label = AppResources.Get("RichEditor_Redo");
        CopyAllText.Text = AppResources.Get("RichEditor_CopyAll");
        ExportTxtText.Text = AppResources.Get("RichEditor_ExportTxt");
        ExportTxtItem.Text = AppResources.Get("RichEditor_ExportAsTxt");
        ExportWordItem.Text = AppResources.Get("RichEditor_ExportAsWord");
        ExportMdItem.Text = AppResources.Get("RichEditor_ExportAsMd");
    }

    private void CenterWindow()
    {
        var displayArea = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest);
        if (displayArea is null) return;
        var wa = displayArea.WorkArea;
        var sz = AppWindow.Size;
        AppWindow.Move(new PointInt32((wa.Width - sz.Width) / 2, (wa.Height - sz.Height) / 2));
    }

    // ── 格式操作 ──────────────────────────────────────────────

    private void BoldButton_Click(object sender, RoutedEventArgs e)
    {
        if (Editor?.Document is null) return;
        var sel = Editor.Document.Selection;
        if (sel is null) return;
        var cf = sel.CharacterFormat;
        cf.Bold = cf.Bold == FormatEffect.On ? FormatEffect.Off : FormatEffect.On;
        sel.CharacterFormat = cf;
    }

    private void ItalicButton_Click(object sender, RoutedEventArgs e)
    {
        if (Editor?.Document is null) return;
        var sel = Editor.Document.Selection;
        if (sel is null) return;
        var cf = sel.CharacterFormat;
        cf.Italic = cf.Italic == FormatEffect.On ? FormatEffect.Off : FormatEffect.On;
        sel.CharacterFormat = cf;
    }

    private void UnderlineButton_Click(object sender, RoutedEventArgs e)
    {
        if (Editor?.Document is null) return;
        var sel = Editor.Document.Selection;
        if (sel is null) return;
        var cf = sel.CharacterFormat;
        cf.Underline = cf.Underline == UnderlineType.Single ? UnderlineType.None : UnderlineType.Single;
        sel.CharacterFormat = cf;
    }

    private void AlignLeftButton_Click(object sender, RoutedEventArgs e) =>
        SetParagraphAlignment(ParagraphAlignment.Left);

    private void AlignCenterButton_Click(object sender, RoutedEventArgs e) =>
        SetParagraphAlignment(ParagraphAlignment.Center);

    private void AlignRightButton_Click(object sender, RoutedEventArgs e) =>
        SetParagraphAlignment(ParagraphAlignment.Right);

    private void SetParagraphAlignment(ParagraphAlignment alignment)
    {
        if (Editor?.Document is null) return;
        var sel = Editor.Document.Selection;
        if (sel is null) return;
        var pf = sel.ParagraphFormat;
        pf.Alignment = alignment;
        sel.ParagraphFormat = pf;
    }

    private void UndoButton_Click(object sender, RoutedEventArgs e)
    {
        if (Editor?.Document is null) return;
        Editor.Document.Undo();
    }

    private void RedoButton_Click(object sender, RoutedEventArgs e)
    {
        if (Editor?.Document is null) return;
        Editor.Document.Redo();
    }

    private void FontSizeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Editor?.Document is null) return;
        if (FontSizeComboBox.SelectedItem is ComboBoxItem item &&
            item.Tag is string tag &&
            float.TryParse(tag, out var size))
        {
            var sel = Editor.Document.Selection;
            if (sel is null) return;
            var cf = sel.CharacterFormat;
            cf.Size = size;
            sel.CharacterFormat = cf;
        }
    }

    private void Editor_SelectionChanged(object sender, RoutedEventArgs e)
    {
        UpdateWordCount();
        SyncFormatBarState();
    }

    private void SyncFormatBarState()
    {
        var sel = Editor.Document.Selection;
        if (sel is null) return;
        var cf = sel.CharacterFormat;
        BoldButton.IsEnabled = true;
        ItalicButton.IsEnabled = true;
        UnderlineButton.IsEnabled = true;
    }

    private void UpdateWordCount()
    {
        if (Editor?.Document is null) return;
        Editor.Document.GetText(TextGetOptions.None, out var text);
        var count = string.IsNullOrEmpty(text) ? 0 : text.TrimEnd('\r').Length;
        WordCountBlock.Text = AppResources.Format("RichEditor_CharCount", count);
    }

    // ── 复制全文 ──────────────────────────────────────────────

    private void CopyAllButton_Click(object sender, RoutedEventArgs e)
    {
        if (Editor?.Document is null) return;
        Editor.Document.GetText(TextGetOptions.None, out var text);
        var pkg = new DataPackage();
        pkg.SetText(text ?? string.Empty);
        Clipboard.SetContent(pkg);

        // 短暂反馈
        CopyAllText.Text = AppResources.Get("RichEditor_Copied");
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(1.5);
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            CopyAllText.Text = AppResources.Get("RichEditor_CopyAll");
            timer.Stop();
        };
        timer.Start();
    }

    // ── 导出 ──────────────────────────────────────────────────

    private void ExportButton_Click(SplitButton sender, SplitButtonClickEventArgs args) =>
        _ = ExportAsAsync("txt");

    private void ExportTxt_Click(object sender, RoutedEventArgs e) =>
        _ = ExportAsAsync("txt");

    private void ExportWord_Click(object sender, RoutedEventArgs e) =>
        _ = ExportAsAsync("docx");

    private void ExportMarkdown_Click(object sender, RoutedEventArgs e) =>
        _ = ExportAsAsync("md");

    private async System.Threading.Tasks.Task ExportAsAsync(string format)
    {
        try
        {
            var picker = new FileSavePicker();
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));

            var baseName = string.IsNullOrWhiteSpace(_documentTitle) ? "document" : _documentTitle;
            picker.SuggestedFileName = baseName;

            switch (format)
            {
                case "docx":
                    picker.FileTypeChoices.Add("Word 文档", new[] { ".docx" });
                    picker.DefaultFileExtension = ".docx";
                    break;
                case "md":
                    picker.FileTypeChoices.Add("Markdown", new[] { ".md" });
                    picker.DefaultFileExtension = ".md";
                    break;
                default:
                    picker.FileTypeChoices.Add("纯文本", new[] { ".txt" });
                    picker.DefaultFileExtension = ".txt";
                    break;
            }

            var file = await picker.PickSaveFileAsync();
            if (file is null) return;

            var plainText = string.Empty;
            if (Editor?.Document is not null)
            {
                Editor.Document.GetText(TextGetOptions.None, out var t);
                plainText = t ?? string.Empty;
            }

            using var stream = await file.OpenStreamForWriteAsync();
            stream.SetLength(0);

            if (format == "docx")
            {
                ExportToWord(stream, plainText, _documentTitle);
            }
            else
            {
                var content = format == "md" ? PlainToMarkdown(plainText) : plainText;
                var bytes = Encoding.UTF8.GetBytes(content);
                await stream.WriteAsync(bytes);
            }

            await stream.FlushAsync();
        }
        catch (Exception ex)
        {
            var dlg = new ContentDialog
            {
                Title = AppResources.Get("RichEditor_ExportFailed"),
                Content = ex.Message,
                CloseButtonText = "OK",
                XamlRoot = RootGrid.XamlRoot,
            };
            await dlg.ShowAsync();
        }
    }

    private static void ExportToWord(Stream outputStream, string plainText, string title)
    {
        using var doc = WordprocessingDocument.Create(outputStream, WordprocessingDocumentType.Document, true);
        var mainPart = doc.AddMainDocumentPart();
        var body = new Body();
        mainPart.Document = new Document(body);

        if (!string.IsNullOrWhiteSpace(title))
        {
            body.AppendChild(new Paragraph(
                new ParagraphProperties(new KeepNext()),
                new Run(
                    new RunProperties(new Bold(), new FontSize { Val = "32" }),
                    new Text(BatchWordDocumentExporter.SanitizeForOpenXml(title))
                    { Space = SpaceProcessingModeValues.Preserve })));
            body.AppendChild(new Paragraph());
        }

        var normalized = plainText.Replace("\r\n", "\n").Replace('\r', '\n');
        foreach (var line in normalized.Split('\n'))
        {
            if (line.Length == 0)
                body.AppendChild(new Paragraph());
            else
                body.AppendChild(new Paragraph(new Run(
                    new Text(BatchWordDocumentExporter.SanitizeForOpenXml(line))
                    { Space = SpaceProcessingModeValues.Preserve })));
        }

        mainPart.Document.Save();
    }

    private static string PlainToMarkdown(string plain)
    {
        // 简单转换：每段之间加空行（Markdown 段落语义）
        var normalized = plain.Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = normalized.Split('\n');
        return string.Join("\n\n", lines);
    }
}
