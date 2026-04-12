namespace OCRTools.Ai.Invoice;

/// <summary>单条 OCR 行在图像像素坐标下的轴对齐包围盒（由 umi dict 词框合并而来）。</summary>
public sealed record OcrLineGeom(string Text, float X1, float Y1, float X2, float Y2);
