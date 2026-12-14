using ConduitLLM.Configuration.ModelCatalogs;

namespace ConduitLLM.Tests.Configuration.ModelCatalogs;

public sealed class CatalogTokenizerTests
{
    [Theory]
    [InlineData("Cl100KBase", TokenizerType.Cl100KBase)]
    [InlineData("cl100k_base", TokenizerType.Cl100KBase)]
    [InlineData("O200KBase", TokenizerType.O200KBase)]
    [InlineData("O200KHarmony", TokenizerType.O200KHarmony)]
    [InlineData("Claude3", TokenizerType.Claude3)]
    [InlineData("Gemini", TokenizerType.Gemini)]
    [InlineData("LLaMA3", TokenizerType.LLaMA3)]
    [InlineData("Mistral", TokenizerType.Mistral)]
    [InlineData("Kimi", TokenizerType.Kimi)]
    [InlineData("MiniMax", TokenizerType.MiniMax)]
    [InlineData("Cohere", TokenizerType.Cohere)]
    [InlineData("BPE", TokenizerType.BPE)]
    [InlineData("Tiktoken", TokenizerType.Tiktoken)]
    public void MapTokenizer_RecognizedValue_Maps(string value, TokenizerType expected)
    {
        Assert.Equal(expected, CatalogModelMapper.MapTokenizer(value));
    }

    [Theory]
    [InlineData("None")]
    [InlineData("")]
    [InlineData(null)]
    public void MapTokenizer_ExplicitlyUnset_MapsToNone(string? value)
    {
        Assert.Equal(TokenizerType.None, CatalogModelMapper.MapTokenizer(value));
    }

    [Theory]
    [InlineData("Cl100kBase")] // wrong casing = typo, not a silent None
    [InlineData("o200k_harmony")]
    [InlineData("SomeNewVocabulary")]
    public void MapTokenizer_UnrecognizedValue_ReturnsNull(string value)
    {
        Assert.Null(CatalogModelMapper.MapTokenizer(value));
    }
}
