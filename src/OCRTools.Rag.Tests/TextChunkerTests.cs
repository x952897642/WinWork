using OCRTools.Rag;
using Xunit;

namespace OCRTools.Rag.Tests;

public class TextChunkerTests
{
    [Fact]
    public void Chunk_EmptyString_ReturnsEmptyList()
    {
        Assert.Empty(TextChunker.Chunk(""));
    }

    [Fact]
    public void Chunk_WhitespaceOnly_ReturnsEmptyList()
    {
        Assert.Empty(TextChunker.Chunk("   \n  "));
    }

    [Fact]
    public void Chunk_ShortText_ReturnsSingleChunk()
    {
        var result = TextChunker.Chunk("Hello world");
        Assert.Single(result);
        Assert.Equal("Hello world", result[0]);
    }

    [Fact]
    public void Chunk_NeverExceedsMaxChunkSize()
    {
        var text = string.Join("\n\n", Enumerable.Repeat("paragraph text here", 20));
        var chunks = TextChunker.Chunk(text, maxChunkSize: 100, overlap: 10);
        Assert.All(chunks, c => Assert.True(c.Length <= 100));
    }
}
