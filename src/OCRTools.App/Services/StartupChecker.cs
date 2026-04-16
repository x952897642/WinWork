using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using OCRTools.Ai;

namespace OCRTools_App.Services;

/// <summary>
/// 应用启动时检查 umi-ocr 就绪性，若缺失或损坏则弹出安装进度对话框。
/// </summary>
public static class StartupChecker
{
    /// <summary>
    /// 会话级标志：用户跳过安装后，本次会话 OCR 功能不可用。
    /// </summary>
    public static bool OcrUnavailableForSession { get; set; }

    /// <summary>
    /// 在主窗口激活后调用。检查 umi-ocr 就绪性，若需要则显示安装对话框。
    /// </summary>
    public static async Task CheckAndPromptAsync(XamlRoot xamlRoot)
    {
        if (AiServices.Models is null)
        {
            return;
        }

        var readiness = await AiServices.Models.GetReadinessAsync("umi-ocr", CancellationToken.None);

        if (readiness.Kind == ModelReadinessKind.Missing || readiness.Kind == ModelReadinessKind.Corrupt)
        {
            var dialog = new InstallProgressDialog(xamlRoot);
            await dialog.ShowAndInstallAsync("umi-ocr");
            // 对话框关闭后继续（用户可能已跳过，OcrUnavailableForSession 已在 dialog 中设置）
        }
    }
}
