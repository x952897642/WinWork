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
            Id: "pdf.split",
            DisplayName: "PDF 拆分",
            Description: "多种拆分模式：按页码范围、固定页数、书签结构或文件大小拆分 PDF。",
            CategoryId: "pdf",
            IconGlyph: "\uE8A1",
            Order: 1
        );

        yield return new ToolDefinition(
            Id: "pdf.to-image",
            DisplayName: "PDF 转图片",
            Description: "批量将 PDF 文件转换为图片，支持 JPG/PNG/BMP 格式及自定义分辨率。",
            CategoryId: "pdf",
            IconGlyph: "\uEB9F",
            Order: 2
        );

        yield return new ToolDefinition(
            Id: "image.to-pdf",
            DisplayName: "图片转 PDF",
            Description: "批量将图片转换为 PDF，支持智能排版、自定义边距、纸张大小和水印。",
            CategoryId: "image",
            IconGlyph: "\uEA90",
            Order: 1
        );

        yield return new ToolDefinition(
            Id: "pdf.compress",
            DisplayName: "PDF 压缩",
            Description: "智能压缩模式：轻度、标准、深度压缩或自定义目标大小，支持批量处理。",
            CategoryId: "pdf",
            IconGlyph: "\uE7B8",
            Order: 3
        );

        yield return new ToolDefinition(
            Id: "pdf.to-searchable",
            DisplayName: "PDF转可搜索PDF",
            Description: "将扫描件或图片PDF转换为可搜索的双层PDF，保留原图并添加可复制的文字层。",
            CategoryId: "pdf",
            IconGlyph: "\uE8D1",
            Order: 4
        );

        yield return new ToolDefinition(
            Id: "privacy.redaction",
            DisplayName: "PDF 脱敏",
            Description: "自动识别并遮盖 PDF 和图片中的敏感信息，如手机号、身份证号、地址、姓名等。",
            CategoryId: "pdf",
            IconGlyph: "\uE72E",
            Order: 5
        );

        yield return new ToolDefinition(
            Id: "llm.chat-test",
            DisplayName: "大模型对话测试",
            Description: "测试本地 LLM 模型对话功能，支持流式输出和模型管理。",
            CategoryId: "ai",
            IconGlyph: "\uE8C0",
            Order: 0,
            IsPro:true
        );
    }
}

