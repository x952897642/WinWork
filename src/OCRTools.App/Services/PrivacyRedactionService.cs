using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using OCRTools.OcrProviders;
using OCRTools_App;
using OCRTools_App.Models;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

using ConversionOptions = OCRTools_App.Models.ConversionOptions;
using ImageOutputFormat = OCRTools_App.Models.ImageOutputFormat;

namespace OCRTools_App.Services;

public class PrivacyRedactionService
{
    static PrivacyRedactionService()
    {
        try
        {
            GlobalFontSettings.FontResolver ??= new SystemFontResolver();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[PrivacyRedaction] Font resolver init failed: {ex.Message}");
        }
    }

    // 正则表达式模式
    private static readonly Dictionary<RedactionType, string> Patterns = new()
    {
        // 手机号/固话：加前后负向断言，防止长串数字误匹配
        { RedactionType.PhoneNumber, @"(?<!\d)(?:\+?86)?1[3-9]\d{9}(?!\d)|(?<!\d)0\d{2,3}-?\d{7,8}(?!\d)" },

        // 身份证号：加前后负向断言，改为非捕获组
        { RedactionType.IdCard, @"(?<!\d)[1-9]\d{5}(?:18|19|20)\d{2}(?:0[1-9]|1[0-2])(?:0[1-9]|[12]\d|3[01])\d{3}[\dXx](?!\d)" },

        // 驾驶证：匹配档案编号/证芯编号等上下文后的12位数字（通常在同一词或紧邻位置）
        { RedactionType.DriverLicense, @"(?:档案编号|档案号|证芯编号)[：:\s]*\d{12}" },

        // 护照：去掉宽泛的 [A-Za-z]\d{8}，补充中国普通护照 E 开头，加前后边界
        { RedactionType.Passport, @"(?<![A-Za-z])[Ee]\d{8}(?!\d)|(?<![A-Za-z])[Gg]\d{8}(?!\d)|(?<![A-Za-z])[Pp]\d{7}(?!\d)|(?<![A-Za-z])[Ss]\d{7,8}(?!\d)|(?<![A-Za-z])[Dd]\d{7,8}(?!\d)" },

        // 地址：限定不跨句/段（[^，。,.]），包含省/市名 + 地址关键词
        { RedactionType.Address, @"(?:北京市|上海市|天津市|重庆市|河北省|山西省|辽宁省|吉林省|黑龙江省|江苏省|浙江省|安徽省|福建省|江西省|山东省|河南省|湖北省|湖南省|广东省|海南省|四川省|贵州省|云南省|陕西省|甘肃省|青海省|台湾省|内蒙古自治区|广西壮族自治区|西藏自治区|宁夏回族自治区|新疆维吾尔自治区|香港|澳门)[^，。,.]{0,50}(?:街道|路|街|巷|大道|胡同|弄|村|镇|乡|区|县|市|自治州|盟|号|室|层|单元|栋|幢|座|小区|大厦|中心|广场|花园|公寓|别墅|院|所|局|办|部|司|厂|店|馆|校|园)" },

        // 姓名：保留带称谓匹配（先生/女士等），无称谓的通过整行上下文检测
        { RedactionType.Name, @"[\u4e00-\u9fa5]{2,4}(?:先生|女士|小姐|老师|医生|律师|工程师|经理|总监|总裁|董事长)" },

        // 公司名：不跨词贪婪匹配，限定为含公司关键词的短文本
        { RedactionType.CompanyName, @"[\u4e00-\u9fa5a-zA-Z0-9]{2,20}(?:有限公司|股份有限公司|有限责任公司|集团公司|集团有限公司|总公司|分公司|子公司|集团|公司|企业|研究院|事务所|工作室|中心|大学|学院|学校|医院|银行)" }
    };

    private static IOcrProvider GetOcrProvider()
    {
        var providerId = OcrProviderIds.Parse(AppSettings.Current.DefaultOcrProviderId);
        if (!App.OcrProviders.TryGet(providerId, out var provider))
            throw new InvalidOperationException($"OCR provider not found: {providerId}");
        return provider;
    }

    public async Task<int> RedactImageAsync(
        string inputPath,
        string outputPath,
        HashSet<RedactionType> selectedTypes,
        Action<PrivacyRedactionStatus> statusCallback,
        CancellationToken cancellationToken = default)
    {
        statusCallback?.Invoke(PrivacyRedactionStatus.Processing);

        try
        {
            // 读取图片为Rgba32格式
            using var image = await Image.LoadAsync<Rgba32>(inputPath, cancellationToken);
            
            // OCR识别
            byte[] imageBytes = await File.ReadAllBytesAsync(inputPath, cancellationToken);
            var ocrProvider = GetOcrProvider();
            var request = new OcrRequest(imageBytes, "chi_sim+eng");
            var ocrResult = await ocrProvider.RecognizeAsync(request, cancellationToken);

            if (ocrResult?.Lines == null || ocrResult.Lines.Count == 0)
            {
                // 没有识别到文字，直接复制
                File.Copy(inputPath, outputPath, true);
                statusCallback?.Invoke(PrivacyRedactionStatus.Completed);
                return 0;
            }

            // 找出需要脱敏的区域
            var redactionRects = FindRedactionAreas(ocrResult.Lines, selectedTypes);

            if (redactionRects.Count > 0)
            {
                // 绘制黑色遮盖 - 使用ProcessPixelRows直接操作像素
                image.ProcessPixelRows(accessor =>
                {
                    foreach (var rect in redactionRects)
                    {
                        // 扩展遮盖区域，确保完全覆盖敏感信息
                        int startX = Math.Max(0, (int)(rect.X - 2));
                        int startY = Math.Max(0, (int)(rect.Y - 2));
                        int endX = Math.Min(accessor.Width, (int)(rect.X + rect.Width + 4));
                        int endY = Math.Min(accessor.Height, (int)(rect.Y + rect.Height + 4));

                        for (int y = startY; y < endY; y++)
                        {
                            var row = accessor.GetRowSpan(y);
                            for (int x = startX; x < endX && x < row.Length; x++)
                            {
                                row[x] = Color.Black;
                            }
                        }
                    }
                });

                await image.SaveAsync(outputPath, cancellationToken);
            }
            else
            {
                // 没有需要脱敏的内容，直接复制
                File.Copy(inputPath, outputPath, true);
            }

            statusCallback?.Invoke(PrivacyRedactionStatus.Completed);
            return redactionRects.Count;
        }
        catch (OperationCanceledException)
        {
            statusCallback?.Invoke(PrivacyRedactionStatus.Cancelled);
            throw;
        }
        catch (Exception ex)
        {
            statusCallback?.Invoke(PrivacyRedactionStatus.Failed);
            System.Diagnostics.Debug.WriteLine($"[PrivacyRedaction] Image redaction failed: {ex}");
            throw new Exception($"脱敏失败: {ex.Message}", ex);
        }
    }

    public async Task<int> RedactPdfAsync(
        string inputPath,
        string outputPath,
        HashSet<RedactionType> selectedTypes,
        Action<PrivacyRedactionStatus> statusCallback,
        CancellationToken cancellationToken = default)
    {
        statusCallback?.Invoke(PrivacyRedactionStatus.Processing);

        try
        {
            // 获取PDF页数
            var pdfService = new PdfToImageService();
            int pageCount = pdfService.TryGetPageCount(inputPath);
            if (pageCount <= 0)
            {
                File.Copy(inputPath, outputPath, true);
                statusCallback?.Invoke(PrivacyRedactionStatus.Completed);
                return 0;
            }

            // PDF脱敏：使用PdfSharp在原页面上添加黑色遮盖层
            int totalRedactions = await RedactPdfWithOverlayAsync(inputPath, outputPath, selectedTypes, cancellationToken);

            if (totalRedactions == 0 && inputPath != outputPath)
            {
                File.Copy(inputPath, outputPath, true);
            }

            statusCallback?.Invoke(PrivacyRedactionStatus.Completed);
            return totalRedactions;
        }
        catch (OperationCanceledException)
        {
            statusCallback?.Invoke(PrivacyRedactionStatus.Cancelled);
            throw;
        }
        catch (Exception ex)
        {
            statusCallback?.Invoke(PrivacyRedactionStatus.Failed);
            System.Diagnostics.Debug.WriteLine($"[PrivacyRedaction] PDF redaction failed: {ex}");
            throw new Exception($"PDF脱敏失败: {ex.Message}", ex);
        }
    }

    private List<System.Drawing.RectangleF> FindRedactionAreas(IReadOnlyList<OcrLine> lines, HashSet<RedactionType> selectedTypes)
    {
        var result = new List<System.Drawing.RectangleF>();

        foreach (var line in lines)
        {
            if (line.Words == null || line.Words.Count == 0)
                continue;

            var matchedWordIndices = new HashSet<int>();

            // 1. 单 word / 相邻 word 合并匹配（处理跨空格、横线等分隔）
            for (int i = 0; i < line.Words.Count; i++)
            {
                if (matchedWordIndices.Contains(i))
                    continue;

                var word = line.Words[i];
                if (string.IsNullOrWhiteSpace(word.Text))
                    continue;

                bool matched = false;
                foreach (var type in selectedTypes)
                {
                    if (!Patterns.TryGetValue(type, out var pattern))
                        continue;

                    // 先尝试单字匹配
                    if (Regex.IsMatch(word.Text, pattern))
                    {
                        result.Add(new System.Drawing.RectangleF(
                            (float)word.BoundingRect.X,
                            (float)word.BoundingRect.Y,
                            (float)word.BoundingRect.Width,
                            (float)word.BoundingRect.Height));
                        matchedWordIndices.Add(i);
                        matched = true;
                        break;
                    }

                    // 尝试与下一个 word 合并（去掉空格/横线）
                    if (i + 1 < line.Words.Count && !matchedWordIndices.Contains(i + 1))
                    {
                        var nextWord = line.Words[i + 1];
                        string combined = (word.Text ?? "") + (nextWord.Text ?? "");
                        string cleaned = Regex.Replace(combined, @"[\s\-]+", "");

                        if (Regex.IsMatch(cleaned, pattern))
                        {
                            float minX = (float)Math.Min(word.BoundingRect.X, nextWord.BoundingRect.X);
                            float minY = (float)Math.Min(word.BoundingRect.Y, nextWord.BoundingRect.Y);
                            float maxX = (float)Math.Max(word.BoundingRect.X + word.BoundingRect.Width, nextWord.BoundingRect.X + nextWord.BoundingRect.Width);
                            float maxY = (float)Math.Max(word.BoundingRect.Y + word.BoundingRect.Height, nextWord.BoundingRect.Y + nextWord.BoundingRect.Height);

                            result.Add(new System.Drawing.RectangleF(minX, minY, maxX - minX, maxY - minY));
                            matchedWordIndices.Add(i);
                            matchedWordIndices.Add(i + 1);
                            matched = true;
                            break;
                        }
                    }
                }
            }

            // 2. 整行匹配（适用于跨多词的：地址、公司名、无称谓姓名、驾驶证上下文）
            string lineText = string.Join("", line.Words.Select(w => w.Text ?? ""));
            var lineRect = GetLineBoundingRect(line);

            foreach (var type in selectedTypes)
            {
                if (type == RedactionType.Address || type == RedactionType.CompanyName)
                {
                    if (Patterns.TryGetValue(type, out var pattern) && Regex.IsMatch(lineText, pattern))
                    {
                        if (!IsRectAlreadyCovered(result, lineRect))
                            result.Add(lineRect);
                    }
                }
                else if (type == RedactionType.Name)
                {
                    // 无称谓姓名：通过上下文关键词 + 2~4 字中文名检测
                    if (Regex.IsMatch(lineText, @"(?:姓名|联系人|经办人|申请人|收件人|发件人|负责人|代表人|签字人|签署人|法人|配偶|亲属|监护人)[：:\s]*[\u4e00-\u9fa5]{2,4}(?!\w)"))
                    {
                        if (!IsRectAlreadyCovered(result, lineRect))
                            result.Add(lineRect);
                    }
                }
                else if (type == RedactionType.DriverLicense)
                {
                    // 驾驶证：行内有驾驶上下文 + 12位数字
                    if (Regex.IsMatch(lineText, @"(?:驾驶证|驾照|档案编号|证芯编号)[^\d]{0,10}\d{12}"))
                    {
                        if (!IsRectAlreadyCovered(result, lineRect))
                            result.Add(lineRect);
                    }
                }
            }
        }

        return DeduplicateRects(result);
    }

    private static System.Drawing.RectangleF GetLineBoundingRect(OcrLine line)
    {
        if (line.Words == null || line.Words.Count == 0)
            return new System.Drawing.RectangleF();

        float minX = float.MaxValue, minY = float.MaxValue;
        float maxX = float.MinValue, maxY = float.MinValue;

        foreach (var word in line.Words)
        {
            minX = Math.Min(minX, (float)word.BoundingRect.X);
            minY = Math.Min(minY, (float)word.BoundingRect.Y);
            maxX = Math.Max(maxX, (float)(word.BoundingRect.X + word.BoundingRect.Width));
            maxY = Math.Max(maxY, (float)(word.BoundingRect.Y + word.BoundingRect.Height));
        }

        return new System.Drawing.RectangleF(minX, minY, maxX - minX, maxY - minY);
    }

    private static bool IsRectAlreadyCovered(List<System.Drawing.RectangleF> rects, System.Drawing.RectangleF rect)
    {
        const float tolerance = 2f;
        return rects.Any(r =>
            Math.Abs(r.X - rect.X) < tolerance &&
            Math.Abs(r.Y - rect.Y) < tolerance &&
            Math.Abs(r.Width - rect.Width) < tolerance &&
            Math.Abs(r.Height - rect.Height) < tolerance);
    }

    private static List<System.Drawing.RectangleF> DeduplicateRects(List<System.Drawing.RectangleF> rects)
    {
        var result = new List<System.Drawing.RectangleF>();
        foreach (var rect in rects)
        {
            if (!IsRectAlreadyCovered(result, rect))
                result.Add(rect);
        }
        return result;
    }

    /// <summary>
    /// PDF真正脱敏：将页面渲染为图片，绘制遮盖后生成双层可搜索PDF
    /// 1. 渲染PDF为图片（彻底移除原文字层）
    /// 2. OCR识别敏感信息位置
    /// 3. 像素级涂黑敏感区域
    /// 4. 对脱敏后的图片再次OCR（获取非敏感文字）
    /// 5. 生成双层PDF：图片层+新的可搜索文字层
    /// </summary>
    private async Task<int> RedactPdfWithOverlayAsync(
        string inputPath,
        string outputPath,
        HashSet<RedactionType> selectedTypes,
        CancellationToken cancellationToken)
    {
        var pdfService = new PdfToImageService();
        var options = new ConversionOptions { Dpi = 200, Format = ImageOutputFormat.Png };
        var ocrProvider = GetOcrProvider();
        int totalRedactions = 0;

        // 获取PDF页数
        int pageCount = pdfService.TryGetPageCount(inputPath);
        if (pageCount <= 0)
        {
            File.Copy(inputPath, outputPath, true);
            return 0;
        }

        // 创建输出PDF
        var outputDocument = new PdfDocument();

        for (int pageIndex = 0; pageIndex < pageCount; pageIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // 渲染页面为图片
            byte[] pagePixels;
            int widthPx = 0, heightPx = 0;
            try
            {
                var (encoded, w, h) = await pdfService.RenderPageEncodedAsync(
                    inputPath, pageIndex, options, cancellationToken);
                pagePixels = encoded;
                widthPx = w;
                heightPx = h;
            }
            catch
            {
                continue;
            }

            // 第1次OCR：识别所有文字，找出敏感区域
            var firstOcrResult = await ocrProvider.RecognizeAsync(
                new OcrRequest(pagePixels, "chi_sim+eng"), cancellationToken);

            // 找出需要脱敏的区域
            var redactionRects = (firstOcrResult?.Lines != null && firstOcrResult.Lines.Count > 0)
                ? FindRedactionAreas(firstOcrResult.Lines, selectedTypes)
                : new List<System.Drawing.RectangleF>();

            totalRedactions += redactionRects.Count;

            // 使用ImageSharp加载图片并绘制遮盖
            using var image = SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.Rgba32>(pagePixels);
            
            if (redactionRects.Count > 0)
            {
                // 绘制黑色遮盖
                image.ProcessPixelRows(accessor =>
                {
                    foreach (var rect in redactionRects)
                    {
                        int startX = Math.Max(0, (int)rect.X - 2);
                        int startY = Math.Max(0, (int)rect.Y - 2);
                        int endX = Math.Min(accessor.Width, (int)(rect.X + rect.Width) + 4);
                        int endY = Math.Min(accessor.Height, (int)(rect.Y + rect.Height) + 4);

                        for (int y = startY; y < endY; y++)
                        {
                            var row = accessor.GetRowSpan(y);
                            for (int x = startX; x < endX && x < row.Length; x++)
                            {
                                row[x] = SixLabors.ImageSharp.Color.Black;
                            }
                        }
                    }
                });
            }

            // 将脱敏后的图片保存为内存流
            using var ms = new System.IO.MemoryStream();
            await image.SaveAsPngAsync(ms, cancellationToken);
            var redactedImageBytes = ms.ToArray();

            // 页面尺寸：200 DPI -> 72 DPI 的转换
            double pageWidthPt = widthPx / 200.0 * 72.0;
            double pageHeightPt = heightPx / 200.0 * 72.0;

            // 创建新页面
            var newPage = outputDocument.AddPage();
            newPage.Width = new XUnit(pageWidthPt);
            newPage.Height = new XUnit(pageHeightPt);

            // 添加图片层
            using var xImage = XImage.FromStream(new System.IO.MemoryStream(redactedImageBytes));
            using var gfx = XGraphics.FromPdfPage(newPage);
            gfx.DrawImage(xImage, 0, 0, pageWidthPt, pageHeightPt);

            // 第2次OCR：对脱敏后的图片进行OCR，获取非敏感文字用于搜索层
            var secondOcrResult = await ocrProvider.RecognizeAsync(
                new OcrRequest(redactedImageBytes, "chi_sim+eng"), cancellationToken);

            // 添加可搜索文字层（透明文字，覆盖在图片上）
            if (secondOcrResult?.Lines != null && secondOcrResult.Lines.Count > 0)
            {
                //AddSearchableTextLayer(gfx, secondOcrResult.Lines, widthPx, heightPx, pageWidthPt, pageHeightPt);
            }
        }

        // 保存输出文档
        outputDocument.Save(outputPath);
        outputDocument.Close();

        return totalRedactions;
    }

    /// <summary>
    /// 在PDF页面上添加可搜索的透明文字层
    /// </summary>
    private void AddSearchableTextLayer(
        XGraphics gfx,
        IReadOnlyList<OcrLine> lines,
        int imageWidthPx,
        int imageHeightPx,
        double pageWidthPt,
        double pageHeightPt)
    {
        try
        {
            // 计算缩放比例：图片像素坐标 -> PDF点坐标
            double scaleX = pageWidthPt / imageWidthPx;
            double scaleY = pageHeightPt / imageHeightPx;

            // 使用透明文字（ARGB: 0,0,0,0 = 完全透明）
            var transparentBrush = new XSolidBrush(XColor.FromArgb(0, 0, 0, 0));

            // 创建基准字体（通过解析器从 Windows 字体目录加载）
            XFont defaultFont;
            try
            {
                defaultFont = new XFont("Arial", 12);
            }
            catch (Exception fontEx)
            {
                System.Diagnostics.Debug.WriteLine($"[PrivacyRedaction] Failed to create font: {fontEx}");
                return; // 字体创建失败则跳过文字层，图片脱敏层仍然保留
            }

            foreach (var line in lines)
            {
                if (line.Words == null || line.Words.Count == 0)
                    continue;

                foreach (var word in line.Words)
                {
                    if (string.IsNullOrWhiteSpace(word.Text))
                        continue;

                    // 跳过黑色块区域（已被脱敏的区域）
                    // 简单判断：如果文字区域全是黑色，则跳过
                    // 这里我们依赖第二次OCR不会识别出黑色块中的文字
                    // 因为黑色块已经把文字完全覆盖了

                    // 将像素坐标转换为PDF坐标
                    double x = word.BoundingRect.X * scaleX;
                    double y = word.BoundingRect.Y * scaleY;
                    double width = word.BoundingRect.Width * scaleX;
                    double height = word.BoundingRect.Height * scaleY;

                    // 计算字体大小（根据区域高度估算）
                    double fontSize = height * 0.8; // 留一些边距
                    if (fontSize < 1) fontSize = 1;
                    if (fontSize > 72) fontSize = 72;

                    try
                    {
                        // 创建字体（基于默认字体的字体族）
                        var font = new XFont(defaultFont.FontFamily.Name, fontSize);

                        // 绘制透明文字
                        // 注意：PdfSharp的Y坐标是从下往上的，需要转换
                        double pdfY = pageHeightPt - y - height;
                        gfx.DrawString(word.Text, font, transparentBrush, new XRect(x, pdfY, width, height), XStringFormats.TopLeft);
                    }
                    catch (Exception drawEx)
                    {
                        // 单个文字绘制失败，记录并继续
                        System.Diagnostics.Debug.WriteLine($"[PrivacyRedaction] Failed to draw text '{word.Text}': {drawEx.Message}");
                    }
                }
            }
        }
        catch (Exception layerEx)
        {
            // 文字层添加失败不影响整体脱敏，记录并继续
            System.Diagnostics.Debug.WriteLine($"[PrivacyRedaction] AddSearchableTextLayer failed: {layerEx}");
        }
    }

    public static List<RedactionOption> GetAllRedactionOptions()
    {
        return new List<RedactionOption>
        {
            new() { Type = RedactionType.PhoneNumber, DisplayName = AppResources.Get("RedactionType_PhoneNumber") },
            new() { Type = RedactionType.IdCard, DisplayName = AppResources.Get("RedactionType_IdCard") },
            new() { Type = RedactionType.DriverLicense, DisplayName = AppResources.Get("RedactionType_DriverLicense") },
            new() { Type = RedactionType.Passport, DisplayName = AppResources.Get("RedactionType_Passport") },
            new() { Type = RedactionType.Address, DisplayName = AppResources.Get("RedactionType_Address") },
            new() { Type = RedactionType.Name, DisplayName = AppResources.Get("RedactionType_Name") },
            new() { Type = RedactionType.CompanyName, DisplayName = AppResources.Get("RedactionType_CompanyName") }
        };
    }

    public static int FindMatches(string text, HashSet<RedactionType> selectedTypes)
    {
        if (string.IsNullOrWhiteSpace(text))
            return 0;

        int count = 0;
        foreach (var type in selectedTypes)
        {
            if (Patterns.TryGetValue(type, out var pattern))
            {
                count += Regex.Matches(text, pattern).Count;
            }
        }
        return count;
    }

    /// <summary>
    /// PdfSharp 字体解析器：从 Windows 系统字体目录加载字体
    /// </summary>
    private class SystemFontResolver : IFontResolver
    {
        private static readonly Dictionary<string, string> FontFiles = new(StringComparer.OrdinalIgnoreCase)
        {
            { "Arial", "arial.ttf" },
            { "Arial#700", "arialbd.ttf" },
            { "Microsoft YaHei", "msyh.ttc" },
            { "Microsoft YaHei UI", "msyh.ttc" },
            { "SimSun", "simsun.ttc" }
        };

        public FontResolverInfo ResolveTypeface(string familyName, bool isBold, bool isItalic)
        {
            var faceName = familyName;
            if (isBold) faceName += "#700";

            if (FontFiles.ContainsKey(faceName))
                return new FontResolverInfo(faceName, false, false);

            return new FontResolverInfo("Arial", false, false);
        }

        public byte[] GetFont(string faceName)
        {
            if (!FontFiles.TryGetValue(faceName, out var fileName))
                fileName = "arial.ttf";

            var path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                "Fonts",
                fileName);

            try
            {
                if (File.Exists(path))
                    return File.ReadAllBytes(path);
            }
            catch { }

            return null;
        }
    }
}
