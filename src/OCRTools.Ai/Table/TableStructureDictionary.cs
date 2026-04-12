using System.Reflection;

namespace OCRTools.Ai.Table;

/// <summary>Paddle <c>table_structure_dict_ch.txt</c> + sos/eos，与 PP-Structure SLANet ONNX 50 类一致。</summary>
public static class TableStructureDictionary
{
    public const string BegStr = "sos";
    public const string EndStr = "eos";

    public static readonly string[] TdTokens = ["<td>", "</td>"];

    public static string[] LoadCharacters()
    {
        var assembly = typeof(TableStructureDictionary).Assembly;
        var name = assembly.GetManifestResourceNames()
            .Single(n => n.EndsWith("table_structure_dict_ch.txt", StringComparison.OrdinalIgnoreCase));
        using var stream = assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Embedded resource not found: {name}");
        using var reader = new StreamReader(stream);
        var lines = new List<string>();
        while (reader.ReadLine() is { } line)
        {
            var t = line.Trim('\r');
            if (t.Length > 0)
            {
                lines.Add(t);
            }
        }

        var chars = new List<string> { BegStr };
        chars.AddRange(lines);
        chars.Add(EndStr);
        return chars.ToArray();
    }
}
