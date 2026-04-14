using System.Collections.Generic;
using System.IO;
using System.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using OCRTools_App.Models;

namespace OCRTools_App.Services;

public static class InvoiceXlsxExporter
{
    public static void Export(IReadOnlyList<InvoiceBatchItem> items, Stream outputStream)
    {
        using var doc = SpreadsheetDocument.Create(outputStream, SpreadsheetDocumentType.Workbook, true);
        var wbPart = doc.AddWorkbookPart();
        wbPart.Workbook = new Workbook();

        var wsPart = wbPart.AddNewPart<WorksheetPart>();
        var sheetData = new SheetData();
        wsPart.Worksheet = new Worksheet(sheetData);

        var sheets = wbPart.Workbook.AppendChild(new Sheets());
        sheets.AppendChild(new Sheet
        {
            Id = wbPart.GetIdOfPart(wsPart),
            SheetId = 1,
            Name = "Invoices",
        });

        var fieldColumns = BuildFieldColumns(items);

        // Header
        var headerCells = new List<Cell>
        {
            CellText("FileName"),
            CellText("Page"),
        };
        headerCells.AddRange(fieldColumns.Select(c => CellText(c.DisplayName)));
        sheetData.AppendChild(new Row(headerCells));

        foreach (var item in items)
        {
            var rowCells = new List<Cell>
            {
                CellText(item.DisplayName),
                CellText(item.PageIndex >= 0 ? (item.PageIndex + 1).ToString() : string.Empty),
            };

            foreach (var col in fieldColumns)
            {
                var value = item.Fields.FirstOrDefault(f => f.FieldKey == col.FieldKey)?.Value ?? string.Empty;
                rowCells.Add(CellText(BatchWordDocumentExporter.SanitizeForOpenXml(value)));
            }

            var row = new Row(rowCells);
            sheetData.AppendChild(row);
        }

        wbPart.Workbook.Save();
        wsPart.Worksheet.Save();
    }

    private static List<(string FieldKey, string DisplayName)> BuildFieldColumns(IReadOnlyList<InvoiceBatchItem> items)
    {
        var cols = new List<(string FieldKey, string DisplayName)>();
        var seen = new HashSet<string>();
        foreach (var item in items)
        {
            foreach (var f in item.Fields)
            {
                if (!seen.Add(f.FieldKey))
                {
                    continue;
                }

                cols.Add((f.FieldKey, f.DisplayName));
            }
        }

        return cols;
    }

    private static Cell CellText(string? value)
    {
        var v = value ?? string.Empty;
        return new Cell
        {
            DataType = CellValues.InlineString,
            InlineString = new InlineString(new Text(v) { Space = SpaceProcessingModeValues.Preserve }),
        };
    }
}

