using Gaggle.Speech;

namespace Gaggle.Tests;

/// <summary>
/// The vocabulary is one more thing handed to Whisper, so what matters is its shape
/// (bounded, no blanks, nothing that splits a term) and that Whisper reading it back
/// from noise is caught rather than sent.
/// </summary>
public class VocabularyPromptTests
{
    [Fact]
    public void NoTermsMeansNoPrompt()
    {
        Assert.Null(VocabularyPrompt.Build(null));
        Assert.Null(VocabularyPrompt.Build([]));
        Assert.Null(VocabularyPrompt.Build(["", "   ", null]));
    }

    [Fact]
    public void JoinsTermsInOrderWithoutBlanksOrRepeats()
    {
        string? prompt = VocabularyPrompt.Build(["Cornizzolo", " Bisbino ", "", "cornizzolo", "FC1"]);

        Assert.Equal("Cornizzolo, Bisbino, FC1", prompt);
    }

    [Fact]
    public void ACommaOrNewlineInsideATermCannotSplitIt()
    {
        string? prompt = VocabularyPrompt.Build(["Alzate,\nBrianza"]);

        Assert.Equal("Alzate Brianza", prompt);
    }

    [Fact]
    public void StaysWithinTheLimitAndEndsOnAWholeTerm()
    {
        string[] terms = [.. Enumerable.Range(0, 200).Select(i => $"Turnpoint{i}")];

        string? prompt = VocabularyPrompt.Build(terms);

        Assert.NotNull(prompt);
        Assert.True(prompt.Length <= VocabularyPrompt.MaxChars, $"{prompt.Length} characters");
        Assert.StartsWith("Turnpoint0, ", prompt, StringComparison.Ordinal);
        Assert.Matches(@"Turnpoint\d+$", prompt);
    }

    [Fact]
    public void HasNoEnglishLeadIn()
    {
        // With translation off, an English preamble nudges the output towards English.
        Assert.Equal("termica", VocabularyPrompt.Build(["termica"]));
    }

    [Theory]
    [InlineData("Cornizzolo, Bisbino.")]
    [InlineData("cornizzolo bisbino alzate brianza")]
    [InlineData("Bisbino, Alzate Brianza, termica")]
    public void ARunOfTheVocabularyIsAnEcho(string transcript)
    {
        Assert.True(VocabularyPrompt.IsEcho(transcript, "Cornizzolo, Bisbino, Alzate Brianza, termica"));
    }

    [Theory]
    [InlineData("Cornizzolo")]
    [InlineData("Alzate Brianza")]
    [InlineData("sono in termica sopra il Cornizzolo")]
    [InlineData("Bisbino Cornizzolo")]
    public void ASingleTermOrARealSentenceIsNot(string transcript)
    {
        Assert.False(VocabularyPrompt.IsEcho(transcript, "Cornizzolo, Bisbino, Alzate Brianza, termica"));
    }

    [Fact]
    public void AnEchoCutShortByTheLengthLimitIsStillAnEcho()
    {
        // MessageSanitiser truncates to MaxMessageLength before the guard sees the
        // transcript, and the cut lands inside "Alzate Brianza".
        Assert.True(VocabularyPrompt.IsEcho(
            "Cornizzolo, Bisbino, Alzate",
            "Cornizzolo, Bisbino, Alzate Brianza, Grigna, termica"));
    }

    [Fact]
    public void OneTermThatContainsAnotherIsNotAnEcho()
    {
        // A task sheet really does carry "Alzate" and "Alzate Brianza" both, and calling
        // the longer one matches the shorter one inside it.
        Assert.False(VocabularyPrompt.IsEcho("Alzate Brianza", "Cornizzolo, Alzate, Alzate Brianza"));
    }

    [Fact]
    public void WithoutAPromptNothingIsAnEcho()
    {
        Assert.False(VocabularyPrompt.IsEcho("Cornizzolo, Bisbino", null));
    }
}
