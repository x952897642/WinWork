namespace OCRTools.Ai;

public enum ModelReadinessKind
{
    Ready,
    Missing,
    Corrupt,
    InvalidCatalog,
}

public sealed record ModelReadiness(ModelReadinessKind Kind, string? Detail = null);
