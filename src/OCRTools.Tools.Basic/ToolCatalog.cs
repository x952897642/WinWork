using OCRTools.Core.Tools;

namespace OCRTools.Tools.Basic;

public static class ToolCatalog
{
    public static IEnumerable<ToolDefinition> GetTools()
    {
        yield return new ToolDefinition(
            Id: "basic.ocr.image",
            DisplayName: "单图 OCR",
            Description: "选择一张图片并进行文字识别。",
            CategoryId: "ocr",
            IconGlyph: "\uE91B",
            Order: 0
        );

        yield return new ToolDefinition(
            Id: "basic.ocr.batch",
            DisplayName: "批量 OCR",
            Description: "多图批量识别，按置信度标示并合并导出 Word。",
            CategoryId: "ocr",
            IconGlyph: "\uE762",
            Order: 1
        );

        yield return new ToolDefinition(
            Id: "basic.invoice.batch",
            DisplayName: "发票批量识别",
            Description: "导入图片或 PDF，按模板字段批量识别并导出 Excel。",
            CategoryId: "ocr",
            IconGlyph: "\uE8A3",
            Order: 2
        );

        //yield return new ToolDefinition(
        //    Id: "basic.sample",
        //    DisplayName: "示例工具",
        //    Description: "这是一个用于验证工具注册与导航的示例页面。",
        //    CategoryId: "basic",
        //    IconGlyph: "\uE8A5",
        //    Order: 0
        //);

        yield return new ToolDefinition(
            Id: "image.bg-remove",
            DisplayName: "批量抠图",
            Description: "本地离线抠图，无需注册、无需付费，结果保存为透明背景 PNG。",
            CategoryId: "image",
            IconGlyph: "\uEB9F",
            Order: 0
        );

        yield return new ToolDefinition(
            Id: "pdf.merge",
            DisplayName: "PDF 合并",
            Description: "批量选择多个 PDF 文件，拖拽调整顺序后一键合并为单个 PDF。",
            CategoryId: "pdf",
            IconGlyph: "\uEA90",
            Order: 0
        );

        yield return new ToolDefinition(
            Id: "pdf.to-image",
            DisplayName: "PDF 转图片",
            Description: "批量将 PDF 文件转换为图片，支持 JPG/PNG/BMP 格式及自定义分辨率。",
            CategoryId: "pdf",
            IconGlyph: "\uEB9F",
            Order: 1
        );

        yield return new ToolDefinition(
            Id: "rag.knowledge-base",
            DisplayName: "RAG 知识库",
            Description: "将 OCR 文本入库，用自然语言提问，AI 从文档中检索并回答。",
            CategoryId: "ai",
            IconGlyph: "\uE8D4",
            Order: 0
        );
    }
}

