using Microsoft.UI.Xaml.Controls;
using OCRTools_App.Pages.Tools;

namespace OCRTools_App.Services;

public static class ToolNavigation
{
    public static bool TryNavigate(Frame frame, string toolId, object? parameter = null)
    {
        // 后续：改为 ToolRegistry + Map(toolId -> PageType) 自动生成
        switch (toolId)
        {
            case "basic.ocr.image":
                frame.Navigate(typeof(ImageOcrToolPage), parameter);
                return true;
            case "basic.ocr.batch":
                frame.Navigate(typeof(BatchImageOcrPage));
                return true;
            case "basic.invoice.batch":
                frame.Navigate(typeof(InvoiceBatchOcrPage));
                return true;
            case "basic.invoice.template":
                frame.Navigate(typeof(InvoiceTemplateConfigPage), parameter);
                return true;
            case "basic.sample":
                frame.Navigate(typeof(SampleToolPage));
                return true;
            case "image.bg-remove":
                frame.Navigate(typeof(BatchBgRemovePage));
                return true;
            case "pdf.merge":
                frame.Navigate(typeof(PdfMergePage));
                return true;
            case "pdf.split":
                frame.Navigate(typeof(PdfSplitPage));
                return true;
            case "pdf.to-image":
                frame.Navigate(typeof(PdfToImagePage), parameter);
                return true;
            case "image.to-pdf":
                frame.Navigate(typeof(ImageToPdfPage), parameter);
                return true;
            case "pdf.compress":
                frame.Navigate(typeof(PdfCompressPage));
                return true;
            case "pdf.to-searchable":
                frame.Navigate(typeof(PdfToSearchablePage));
                return true;
            case "privacy.redaction":
                frame.Navigate(typeof(PrivacyRedactionPage));
                return true;
            case "llm.chat-test":
                frame.Navigate(typeof(LlmChatTestPage));
                return true;
            default:
                return false;
        }
    }
}

