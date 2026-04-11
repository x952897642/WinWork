using Microsoft.UI.Xaml.Controls;
using OCRTools_App.Pages.Tools;

namespace OCRTools_App.Services;

public static class ToolNavigation
{
    public static bool TryNavigate(Frame frame, string toolId)
    {
        // 后续：改为 ToolRegistry + Map(toolId -> PageType) 自动生成
        switch (toolId)
        {
            case "basic.ocr.image":
                frame.Navigate(typeof(ImageOcrToolPage));
                return true;
            case "basic.ocr.batch":
                frame.Navigate(typeof(BatchImageOcrPage));
                return true;
            case "basic.sample":
                frame.Navigate(typeof(SampleToolPage));
                return true;
            default:
                return false;
        }
    }
}

