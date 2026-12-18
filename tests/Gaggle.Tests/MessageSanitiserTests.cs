using Gaggle.Text;

namespace Gaggle.Tests;

/// <summary>
/// The sanitiser is the last thing standing between raw Whisper output and a live
/// race chat, so these tests are mostly about what must *not* get through.
/// </summary>
public class MessageSanitiserTests
{
    private const int MaxLength = 120;

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\r\n\t")]
    public void RejectsEmptyInput(string? input)
    {
        Assert.Null(MessageSanitiser.Clean(input, MaxLength));
    }

    [Theory]
    [InlineData("Thank you.")]
    [InlineData("thank you")]
    [InlineData("THANK YOU.")]
    [InlineData("Thanks for watching!")]
    [InlineData("Bye.")]
    [InlineData("you")]
    public void RejectsWhisperHallucinations(string input)
    {
        // Whisper produces these confidently from silence or noise.
        Assert.Null(MessageSanitiser.Clean(input, MaxLength));
    }

    [Theory]
    [InlineData("...")]
    [InlineData(".")]
    [InlineData("?!")]
    [InlineData("-- --")]
    public void RejectsPunctuationOnly(string input)
    {
        Assert.Null(MessageSanitiser.Clean(input, MaxLength));
    }

    [Theory]
    [InlineData("[BLANK_AUDIO]")]
    [InlineData("[ Silence ]")]
    [InlineData("(upbeat music)")]
    public void RejectsAnnotationOnlyOutput(string input)
    {
        Assert.Null(MessageSanitiser.Clean(input, MaxLength));
    }

    [Fact]
    public void StripsLeadingAnnotationButKeepsTheSpeech()
    {
        string? result = MessageSanitiser.Clean("(wind blowing) turning left now", MaxLength);

        Assert.Equal("turning left now", result);
    }

    [Fact]
    public void StripsSeveralStackedAnnotations()
    {
        string? result = MessageSanitiser.Clean("[music] (coughs) climbing well here", MaxLength);

        Assert.Equal("climbing well here", result);
    }

    [Fact]
    public void KeepsAnOrdinaryMessageIntact()
    {
        const string message = "Climbing at four knots over the second turnpoint.";

        Assert.Equal(message, MessageSanitiser.Clean(message, MaxLength));
    }

    [Fact]
    public void RemovesNewlinesBecauseEnterWouldSubmitEarly()
    {
        string? result = MessageSanitiser.Clean("turning left\r\nthen climbing", MaxLength);

        Assert.NotNull(result);
        Assert.DoesNotContain('\n', result);
        Assert.DoesNotContain('\r', result);
        Assert.Equal("turning left then climbing", result);
    }

    [Fact]
    public void CollapsesRunsOfWhitespace()
    {
        Assert.Equal("left    turn".Replace("    ", " "), MessageSanitiser.Clean("left    turn", MaxLength));
    }

    [Theory]
    [InlineData("don’t stop", "don't stop")]
    [InlineData("“watch out”", "\"watch out\"")]
    [InlineData("climbing — nicely", "climbing - nicely")]
    [InlineData("wait… now", "wait... now")]
    public void ReplacesCharactersMostLayoutsCannotType(string input, string expected)
    {
        Assert.Equal(expected, MessageSanitiser.Clean(input, MaxLength));
    }

    [Fact]
    public void TruncatesToTheLimit()
    {
        string long_ = string.Join(' ', Enumerable.Repeat("alpha", 60));

        string? result = MessageSanitiser.Clean(long_, MaxLength);

        Assert.NotNull(result);
        Assert.True(result.Length <= MaxLength, $"expected <= {MaxLength}, got {result.Length}");
    }

    [Fact]
    public void TruncationPrefersAWordBoundary()
    {
        string? result = MessageSanitiser.Clean("turning left at the second turnpoint now", 20);

        Assert.Equal("turning left at the", result);
    }

    [Fact]
    public void TruncationDoesNotThrowAwayMostOfAMessage()
    {
        // The only space sits early on, so clipping to it would discard nearly
        // everything; a hard clip is the better trade.
        string? result = MessageSanitiser.Clean("ok abcdefghijklmnopqrstuvwxyz", 20);

        Assert.NotNull(result);
        Assert.True(result.Length > 10, $"lost too much of the message: '{result}'");
    }

    [Fact]
    public void ShortMessagesAreNotTruncated()
    {
        Assert.Equal("left turn", MessageSanitiser.Clean("left turn", 120));
    }

    [Theory]
    [InlineData("café", "cafe")]
    [InlineData("naïve", "naive")]
    [InlineData("Chełmiec", "Chelmiec")]
    [InlineData("Łódź", "Lodz")]
    [InlineData("Straße", "Strasse")]
    [InlineData("plain ascii", "plain ascii")]
    public void FoldToAsciiStripsDiacritics(string input, string expected)
    {
        Assert.Equal(expected, MessageSanitiser.FoldToAscii(input));
    }

    [Theory]
    [InlineData("Subtitles by the Amara.org community")]
    [InlineData("subtitles by the amara.org community.")]
    [InlineData("Amara.org")]
    [InlineData("Thank you for watching!")]
    [InlineData("Please subscribe!")]
    [InlineData("The end.")]
    public void RejectsMultilingualModelHallucinations(string input)
    {
        // The multilingual builds saw far more subtitled video than the ".en" ones and
        // reach for the credits when fed noise. These arrive in English whatever the
        // pilot actually spoke, because the translate task ran on them too.
        Assert.Null(MessageSanitiser.Clean(input, MaxLength));
    }

    [Fact]
    public void FoldsAccentsWhenAskedSoNoLetterIsSilentlyDropped()
    {
        // InputSender.TypeChar drops any character the layout cannot produce, without
        // an error, so an untranslated Polish word would otherwise arrive gutted.
        string? result = MessageSanitiser.Clean("lecę w prawo", MaxLength, foldToAscii: true);

        Assert.Equal("lece w prawo", result);
    }

    [Fact]
    public void LeavesAccentsAloneByDefault()
    {
        Assert.Equal("lecę w prawo", MessageSanitiser.Clean("lecę w prawo", MaxLength));
    }

    [Fact]
    public void FoldingDoesNotDisturbEnglish()
    {
        const string message = "Climbing at four knots over the second turnpoint.";

        Assert.Equal(message, MessageSanitiser.Clean(message, MaxLength, foldToAscii: true));
    }

    // ----------------------------------------------------- Output typed as spoken

    [Theory]
    [InlineData("Sottotitoli creati dalla comunità Amara.org")]
    [InlineData("Sottotitoli creati dalla comunita Amara.org.")]
    [InlineData("Grazie per la visione!")]
    public void RejectsItalianHallucinationsWhenTheOutputIsItalian(string input)
    {
        Assert.Null(MessageSanitiser.Clean(input, MaxLength, outputLanguage: "it"));
    }

    [Theory]
    [InlineData("Napisy stworzone przez społeczność Amara.org", "pl")]
    [InlineData("Untertitel der Amara.org-Community", "de")]
    [InlineData("Subtítulos realizados por la comunidad de Amara.org", "es")]
    public void RejectsTheSubtitleCreditsInEachLanguage(string input, string language)
    {
        Assert.Null(MessageSanitiser.Clean(input, MaxLength, outputLanguage: language));
    }

    [Fact]
    public void UnderDetectionEveryLanguagesListApplies()
    {
        // Typed as spoken with the language left to detection, the output could be in
        // any of them.
        Assert.Null(MessageSanitiser.Clean("Grazie per la visione.", MaxLength, outputLanguage: "auto"));
        Assert.Null(MessageSanitiser.Clean("Untertitel der Amara.org-Community", MaxLength, outputLanguage: "auto"));
    }

    [Fact]
    public void TheEnglishListStillAppliesToOutputThatIsNotEnglish()
    {
        // Whisper reaches for "Thank you." from silence whatever it was asked for.
        Assert.Null(MessageSanitiser.Clean("Thank you.", MaxLength, outputLanguage: "it"));
    }

    [Theory]
    [InlineData("Grazie.")]
    [InlineData("grazie")]
    public void AThankYouInItalianStillSends(string message)
    {
        // A real message in a club race, far more often than it is a hallucination.
        Assert.Equal(message, MessageSanitiser.Clean(message, MaxLength, outputLanguage: "it"));
    }

    [Fact]
    public void ALanguagesListDoesNotApplyToEnglishOutput()
    {
        // Translated output is English; "grazie" in it is a word somebody said.
        Assert.Equal("Grazie", MessageSanitiser.Clean("Grazie", MaxLength, outputLanguage: "en"));
        Assert.Equal("Grazie", MessageSanitiser.Clean("Grazie", MaxLength));
    }

    [Fact]
    public void AStockPhraseInsideARealMessageStillSends()
    {
        const string message = "Grazie, ci vediamo al traguardo";

        Assert.Equal(message, MessageSanitiser.Clean(message, MaxLength, outputLanguage: "it"));
    }

    [Theory]
    [InlineData("sono in termica sopra il Cornizzolo, due metri")]
    [InlineData("base nubi a milleottocento")]
    [InlineData("perché sei così basso?")]
    public void KeepsItalianRadioCallsAndTheirAccents(string message)
    {
        Assert.Equal(message, MessageSanitiser.Clean(message, MaxLength, outputLanguage: "it"));
    }
}
