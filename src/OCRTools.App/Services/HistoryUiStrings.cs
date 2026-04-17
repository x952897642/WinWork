using System;
using OCRTools.Data.Ocr;

namespace OCRTools_App.Services;

/// <summary>历史列表/详情中与 <see cref="OcrOperationListRow"/> 相关的展示用本地化文案。</summary>
public static class HistoryUiStrings
{
    /// <summary>列表行副标题中的「引擎/工具」段：优先按 ProviderId、其次按 ToolId 映射，最后回退数据库原文。</summary>
    public static string LocalizeProviderSubtitle(OcrOperationListRow r)
    {
        if (string.Equals(r.ProviderId, "umi-ocr", StringComparison.Ordinal))
        {
            return AppResources.Get("OcrProvider_UmiLabel");
        }

        if (string.Equals(r.ProviderId, "microsoft", StringComparison.Ordinal))
        {
            return AppResources.Get("OcrProvider_MicrosoftLabel");
        }

        if (string.Equals(r.ToolId, ToolIds.PdfMerge, StringComparison.Ordinal))
        {
            return AppResources.Get("Tool_pdf_merge_Name");
        }

        if (string.Equals(r.ToolId, ToolIds.PdfToImage, StringComparison.Ordinal))
        {
            return AppResources.Get("Tool_pdf_to_image_Name");
        }

        if (string.Equals(r.ToolId, ToolIds.BgRemoval, StringComparison.Ordinal))
        {
            return AppResources.Get("Tool_image_bg_remove_Name");
        }

        return r.ProviderDisplayName;
    }
}
