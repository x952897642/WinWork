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
        var baseTitle = AppResources.Get("RichEditor_WindowTitle");
        var fullTitle = string.IsNullOrWhiteSpace(args.Title)
            ? baseTitle
            : $"{baseTitle} — {args.Title}";

        // Window.Title 不适合用 x:Uid 本地化（会触发 XamlParseException），改为代码设置
        Title = fullTitle;
        AppTitleBar.Title = fullTitle;

        AppWindow.Resize(new SizeInt32(900, 680));
        CenterWindow();

        AppSettings.Current.ApplyThemeToRoot(RootGrid);
        ApplyLocalization();

        Editor.Loaded += (_, _) =>
        {
            if (!string.IsNullOrEmpty(args.InitialText))
                Editor.Document.SetText(TextSetOptions.None, args.InitialText);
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
        if (Editor?.Document is null) return;
        var sel = Editor.Document.Selection;
        if (sel is null) return;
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

        CopyAllText.Text = AppResources.Get("RichEditor_Copied");
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(1.5);
        timer.IsRepeating = false;
        timer.Tick += (_, _) => { CopyAllText.Text = AppResources.Get("RichEditor_CopyAll"); timer.Stop(); };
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

            // 去掉标题里可能带的文件扩展名，避免出现 "foo.png.docx"
            var baseName = string.IsNullOrWhiteSpace(_documentTitle) ? "document" : _documentTitle;
            baseName = Path.GetFileNameWithoutExtension(baseName);
            picker.SuggestedFileName = baseName;

            switch (format)
            {
                case "docx":
                    picker.FileTypeChoices.Add(AppResources.Get("RichEditor_WordFileType"), new[] { ".docx" });
                    picker.DefaultFileExtension = ".docx";
                    break;
                case "md":
                    picker.FileTypeChoices.Add("Markdown", new[] { ".md" });
                    picker.DefaultFileExtension = ".md";
                    break;
                default:
                    picker.FileTypeChoices.Add(AppResources.Get("Code_RichEditor_PureTextFileType"), new[] { ".txt" });
                    picker.DefaultFileExtension = ".txt";
                    break;
            }

            var file = await picker.PickSaveFileAsync();
            if (file is null) return;

            using var stream = await file.OpenStreamForWriteAsync();
            stream.SetLength(0);

            if (format == "docx")
            {
                // 用 ITextDocument API 直接读取格式，避免 RTF 编码问题
                ExportDocumentToWord(stream, Editor, _documentTitle);
            }
            else
            {
                var plainText = string.Empty;
                if (Editor?.Document is not null)
                {
                    Editor.Document.GetText(TextGetOptions.None, out var t);
                    plainText = t ?? string.Empty;
                }
                var content = format == "md" ? PlainToMarkdown(plainText) : plainText;
                var bytes = Encoding.UTF8.GetBytes(content);
                await stream.WriteAsync(bytes);
            }

            await stream.FlushAsync();

            // 保存成功反馈：在底部状态栏显示 2 秒
            ShowStatusFeedback(AppResources.Format("RichEditor_SavedTo", file.Name));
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

    private void ShowStatusFeedback(string message)
    {
        WordCountBlock.Text = message;
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(2.5);
        timer.IsRepeating = false;
        timer.Tick += (_, _) => { UpdateWordCount(); timer.Stop(); };
        timer.Start();
    }

    // ── Word 导出（通过 ITextDocument API 读取格式，无编码问题）────────

    /// <summary>
    /// 逐字符遍历 ITextDocument，在格式发生变化时切分 run，
    /// 在段落边界（\r）切分段落，写入 OpenXml Word 文档。
    /// </summary>
    private static void ExportDocumentToWord(Stream outputStream, RichEditBox editor, string title)
    {
        var doc = editor.Document;
        using var wordDoc = WordprocessingDocument.Create(outputStream, WordprocessingDocumentType.Document, true);
        var mainPart = wordDoc.AddMainDocumentPart();
        var body = new Body();
        mainPart.Document = new Document(body);

        // 可选标题行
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

        // 获取全文长度
        doc.GetText(TextGetOptions.None, out var fullText);
        if (string.IsNullOrEmpty(fullText))
        {
            body.AppendChild(new Paragraph());
            mainPart.Document.Save();
            return;
        }

        // 按 \r 拆成段落（RichEditBox 用 \r 作段落分隔符）
        // 末尾通常有一个多余的 \r，去掉
        var paraTexts = fullText.TrimEnd('\r').Split('\r');

        // 记录每段在全文中的起始字符偏移，用于定位 ITextRange
        int offset = 0;
        foreach (var paraText in paraTexts)
        {
            var wp = new Paragraph();

            if (paraText.Length == 0)
            {
                body.AppendChild(wp);
                offset += 1; // 跳过 \r
                continue;
            }

            // 读取段落对齐（取段落第一个字符的段落格式）
            var paraRange = doc.GetRange(offset, offset + 1);
            var pf = paraRange.ParagraphFormat;
            var alignment = pf.Alignment;
            if (alignment == ParagraphAlignment.Center || alignment == ParagraphAlignment.Right)
            {
                var jc = alignment == ParagraphAlignment.Center
                    ? JustificationValues.Center
                    : JustificationValues.Right;
                wp.AppendChild(new ParagraphProperties(new Justification { Val = jc }));
            }

            // 逐字符扫描，在格式变化处切分 run
            var runText = new StringBuilder();
            bool curBold = false, curItalic = false, curUnderline = false;
            float curSize = 12f;
            bool first = true;

            for (int ci = 0; ci < paraText.Length; ci++)
            {
                var charRange = doc.GetRange(offset + ci, offset + ci + 1);
                var cf = charRange.CharacterFormat;
                bool b = cf.Bold == FormatEffect.On;
                bool it = cf.Italic == FormatEffect.On;
                bool ul = cf.Underline != UnderlineType.None;
                float sz = cf.Size > 0 ? cf.Size : 12f;

                bool formatChanged = !first && (b != curBold || it != curItalic || ul != curUnderline || Math.Abs(sz - curSize) > 0.1f);

                if (formatChanged)
                {
                    // 提交上一段 run
                    AppendRun(wp, runText.ToString(), curBold, curItalic, curUnderline, curSize);
                    runText.Clear();
                }

                if (first || formatChanged)
                {
                    curBold = b; curItalic = it; curUnderline = ul; curSize = sz;
                    first = false;
                }

                runText.Append(paraText[ci]);
            }

            // 提交最后一段 run
            if (runText.Length > 0)
                AppendRun(wp, runText.ToString(), curBold, curItalic, curUnderline, curSize);

            body.AppendChild(wp);
            offset += paraText.Length + 1; // +1 for \r
        }

        mainPart.Document.Save();
    }

    private static void AppendRun(Paragraph wp, string text, bool bold, bool italic, bool underline, float sizePt)
    {
        if (string.IsNullOrEmpty(text)) return;
        var rp = new RunProperties();
        if (bold) rp.AppendChild(new Bold());
        if (italic) rp.AppendChild(new Italic());
        if (underline) rp.AppendChild(new Underline { Val = UnderlineValues.Single });
        // Word FontSize 单位是半磅
        rp.AppendChild(new FontSize { Val = ((int)(sizePt * 2)).ToString() });

        var wr = new Run();
        if (rp.HasChildren) wr.AppendChild(rp);
        wr.AppendChild(new Text(BatchWordDocumentExporter.SanitizeForOpenXml(text))
            { Space = SpaceProcessingModeValues.Preserve });
        wp.AppendChild(wr);
    }

    private static string PlainToMarkdown(string plain)
    {
        var normalized = plain.Replace("\r\n", "\n").Replace('\r', '\n');
        return string.Join("\n\n", normalized.Split('\n'));
    }
}
