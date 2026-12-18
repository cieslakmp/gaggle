using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Gaggle.Text;

/// <summary>
/// Turns raw Whisper output into something safe to type into a game chat prompt.
///
/// Three problems to solve. Whisper emits smart quotes and dashes that most keyboard
/// layouts cannot type. It emits newlines, which would submit the message early
/// because Enter is the send key. And on near-silent audio it hallucinates a small
/// set of stock phrases from its training data.
/// </summary>
public static partial class MessageSanitiser
{
    /// <summary>
    /// Phrases Whisper produces from silence or noise. Compared against the whole
    /// sanitised message, never as a substring, so a genuine "thank you" still sends.
    /// </summary>
    private static readonly HashSet<string> Hallucinations = new(StringComparer.OrdinalIgnoreCase)
    {
        "thank you.",
        "thank you",
        "thanks for watching!",
        "thanks for watching.",
        "you",
        "bye.",
        "bye",
        ".",
        "[blank_audio]",
        "(upbeat music)",
        "[music]",

        // The multilingual models were trained on far more subtitled video than the
        // ".en" ones, and fed noise they reach for the credits. These survive
        // translation, so they arrive in English whatever was spoken.
        "thank you for watching!",
        "thank you for watching.",
        "thanks for watching",
        "subtitles by the amara.org community",
        "subtitles by the amara.org community.",
        "amara.org",
        "subtitles by steamteamextra",
        "please subscribe!",
        "the end.",
        "the end",
    };

    /// <summary>
    /// The same failure in the languages that can now reach chat untranslated. Kept
    /// beside <see cref="Hallucinations"/> rather than merged into it: that list is
    /// Whisper's English output and stays English, and these only apply when the
    /// output is not English.
    ///
    /// Written without trailing punctuation and without accents, and compared the
    /// same way (<see cref="PhraseKey"/>), because Whisper is not consistent about
    /// either. Still matched against the whole message, so "grazie, ci vediamo in
    /// finale" goes out. Only phrases actually seen from Whisper belong here — a
    /// guess at what it might say is a message that will one day be swallowed.
    ///
    /// "Grazie" alone is deliberately absent, although Whisper does produce it from
    /// silence: in an Italian race it is also one of the commonest real messages, and
    /// the RMS gate is what keeps silence away from here in the first place.
    /// </summary>
    private static readonly Dictionary<string, HashSet<string>> HallucinationsByLanguage =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["it"] = Phrases(
                "sottotitoli creati dalla comunita amara.org",
                "sottotitoli a cura di qtss",
                "sottotitoli e revisione a cura di qtss",
                "grazie per la visione"),
            ["pl"] = Phrases("napisy stworzone przez społeczność amara.org"),
            ["de"] = Phrases("untertitel der amara.org-community"),
            ["es"] = Phrases("subtitulos realizados por la comunidad de amara.org"),
        };

    private static readonly Dictionary<char, string> Replacements = new()
    {
        ['‘'] = "'",
        ['’'] = "'",
        ['“'] = "\"",
        ['”'] = "\"",
        ['–'] = "-",
        ['—'] = "-",
        ['…'] = "...",
        [' '] = " ",
    };

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRun();

    [GeneratedRegex(@"^\s*[\[\(][^\]\)]*[\]\)]\s*")]
    private static partial Regex LeadingAnnotation();

    /// <summary>
    /// Cleans a transcript. Returns null when nothing worth sending survives —
    /// empty audio, an annotation-only result, or a known hallucination.
    /// </summary>
    /// <param name="foldToAscii">
    /// Strips accents before returning. Set for non-English speech: the output is
    /// meant to be English, but Whisper sometimes leaves a short interjection
    /// untranslated, and <see cref="Interop.InputSender.TypeChar"/> silently drops any
    /// character the keyboard layout cannot produce — so "łopata" would reach chat as
    /// "opata" with no error anywhere. Folding first loses the accent instead of the
    /// letter. Lossless for text that is already English.
    /// </param>
    /// <param name="outputLanguage">
    /// The language the transcript is in: null or "en" when it is English, translated
    /// or not; a code when it was typed as spoken; "auto" when it was typed as spoken
    /// and the language was left to detection, which checks every list there is. The
    /// English list applies whatever this says — Whisper reaches for English stock
    /// phrases from silence whatever it was asked for.
    /// </param>
    public static string? Clean(
        string? raw,
        int maxLength,
        bool foldToAscii = false,
        string? outputLanguage = null)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        string text = raw;

        // Whisper brackets non-speech as [BLANK_AUDIO], (wind blowing) and similar.
        while (LeadingAnnotation().IsMatch(text))
        {
            text = LeadingAnnotation().Replace(text, string.Empty, 1);
        }

        var builder = new StringBuilder(text.Length);

        foreach (char ch in text)
        {
            if (Replacements.TryGetValue(ch, out string? replacement))
            {
                builder.Append(replacement);
                continue;
            }

            // Drop control characters (newlines included) rather than typing them:
            // a newline mid-message would submit it half-finished.
            if (char.IsControl(ch))
            {
                builder.Append(' ');
                continue;
            }

            builder.Append(ch);
        }

        text = WhitespaceRun().Replace(builder.ToString(), " ").Trim();

        if (text.Length == 0
            || Hallucinations.Contains(text)
            || IsLocalHallucination(text, outputLanguage))
        {
            return null;
        }

        // A result that is only punctuation carries no message.
        if (text.All(ch => char.IsPunctuation(ch) || char.IsSymbol(ch) || char.IsWhiteSpace(ch)))
        {
            return null;
        }

        if (foldToAscii)
        {
            text = FoldToAscii(text);
        }

        return Truncate(text, maxLength);
    }

    private static bool IsLocalHallucination(string text, string? outputLanguage)
    {
        if (string.IsNullOrEmpty(outputLanguage) || Speech.SpokenLanguage.IsEnglish(outputLanguage))
        {
            return false;
        }

        string key = PhraseKey(text);

        if (Speech.SpokenLanguage.IsAuto(outputLanguage))
        {
            return HallucinationsByLanguage.Values.Any(phrases => phrases.Contains(key));
        }

        return HallucinationsByLanguage.TryGetValue(outputLanguage, out HashSet<string>? known)
            && known.Contains(key);
    }

    private static HashSet<string> Phrases(params ReadOnlySpan<string> phrases)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string phrase in phrases)
        {
            set.Add(PhraseKey(phrase));
        }

        return set;
    }

    /// <summary>A phrase without its accents or the punctuation it ends on.</summary>
    private static string PhraseKey(string phrase) =>
        FoldToAscii(phrase).Trim().TrimEnd('.', '!', '?', '…').TrimEnd();

    /// <summary>Trims to the length limit, preferring a word boundary.</summary>
    private static string Truncate(string text, int maxLength)
    {
        if (maxLength <= 0 || text.Length <= maxLength)
        {
            return text;
        }

        string clipped = text[..maxLength];
        int lastSpace = clipped.LastIndexOf(' ');

        // Only fall back to the word boundary if it does not throw most of the
        // message away.
        if (lastSpace > maxLength / 2)
        {
            clipped = clipped[..lastSpace];
        }

        return clipped.TrimEnd();
    }

    /// <summary>Best-effort fold of accented characters to ASCII for stubborn layouts.</summary>
    public static string FoldToAscii(string text)
    {
        // Decomposition handles any accent Unicode stores as letter-plus-mark, which
        // is most of them. A letter whose stroke or ligature is part of the character
        // itself has no decomposition, so it survives the loop below only to be dropped
        // by a layout with no key for it — "Chełmiec" reaching a live race as
        // "Chemiec". These are the ones the languages in SpokenLanguage.Available can
        // produce; a script with no Latin form at all is still reported as skipped.
        text = text.Replace("ł", "l").Replace("Ł", "L").Replace("ß", "ss");

        string decomposed = text.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);

        foreach (char ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(ch);
            }
        }

        return builder.ToString().Normalize(NormalizationForm.FormC);
    }
}
