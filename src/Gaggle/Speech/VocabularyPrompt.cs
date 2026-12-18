using System.Globalization;
using System.Text;

namespace Gaggle.Speech;

/// <summary>
/// Turns a list of words the pilot expects to say — turnpoints, airfields, gliding
/// terms, competition numbers — into the initial prompt Whisper is primed with.
///
/// Whisper spells a word it has seen in the prompt far more reliably than one it has
/// to guess from the sound, and a race is full of words no training set had: a
/// turnpoint called "Cornizzolo" comes back as something that merely sounds like it.
///
/// This is a fixed list, not the previous message. Carrying the last transcript in as
/// context stays off (<c>WithNoContext</c>), because that is what lets one chat line
/// bleed into the next.
/// </summary>
public static class VocabularyPrompt
{
    /// <summary>
    /// Longest prompt built, in characters.
    ///
    /// whisper.cpp keeps at most half its 448-token text context for the prompt, 224
    /// tokens, and when there are more it drops the <em>start</em> — silently. Place
    /// names in anything but English tokenise badly, two or three characters a token,
    /// so this stays well under the limit rather than finding it by losing the first
    /// turnpoint of the task.
    /// </summary>
    public const int MaxChars = 450;

    private const string Separator = ", ";

    /// <summary>
    /// Joins the terms into a prompt, or returns null when there are none. Blank and
    /// repeated terms are dropped, and the list stops at the last whole term that fits.
    ///
    /// Deliberately a bare list with no English lead-in such as "Vocabulary:": with
    /// translation off, an English prompt nudges Whisper towards English output.
    /// </summary>
    public static string? Build(IEnumerable<string?>? terms)
    {
        if (terms is null)
        {
            return null;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var prompt = new StringBuilder();

        foreach (string? raw in terms)
        {
            string term = Tidy(raw);

            if (term.Length == 0 || !seen.Add(term))
            {
                continue;
            }

            int needed = (prompt.Length == 0 ? 0 : Separator.Length) + term.Length;

            if (prompt.Length + needed > MaxChars)
            {
                break;
            }

            if (prompt.Length > 0)
            {
                prompt.Append(Separator);
            }

            prompt.Append(term);
        }

        return prompt.Length == 0 ? null : prompt.ToString();
    }

    /// <summary>
    /// True when a transcript is the prompt read back rather than anything said.
    ///
    /// A prompt is one more thing Whisper can repeat when the audio gives it nothing
    /// to work with, and the RMS gate does not catch noise that is loud but wordless —
    /// wind, a cough, the canopy. What comes back then is a run of the prompt's own
    /// terms in the prompt's own order. Two or more of them, and nothing else, is
    /// treated as an echo. One term alone is not: "Cornizzolo" is a perfectly good
    /// thing to say on the radio.
    /// </summary>
    public static bool IsEcho(string? transcript, string? prompt)
    {
        if (string.IsNullOrWhiteSpace(transcript) || string.IsNullOrWhiteSpace(prompt))
        {
            return false;
        }

        string said = Normalise(transcript);
        string[] terms = [.. prompt.Split(',').Select(Normalise).Where(term => term.Length > 0)];

        // The terms from some point on, in the prompt's own order, with the transcript
        // either all of them or the start of them — the sanitiser truncates before this
        // runs, and the cut lands inside a term as often as not. It has to reach past
        // the first term to count: matching each term wherever it appeared instead found
        // "Alzate" a second time inside "Alzate Brianza", and swallowed a real call of
        // the longer name.
        for (int first = 0; first < terms.Length - 1; first++)
        {
            string run = string.Join(' ', terms[first..]);

            if (said.Length > terms[first].Length
                && (run == said || run.StartsWith($"{said} ", StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Trims a term and strips anything that would change the prompt's shape: a comma
    /// would split one term into two, and a newline means nothing to Whisper.
    /// </summary>
    private static string Tidy(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(raw.Length);

        foreach (char ch in raw)
        {
            builder.Append(ch == ',' || char.IsControl(ch) ? ' ' : ch);
        }

        return string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Lower case, no accents, letters and digits only, single spaces.</summary>
    private static string Normalise(string text)
    {
        string decomposed = text.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);

        foreach (char ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            builder.Append(char.IsLetterOrDigit(ch) ? char.ToLowerInvariant(ch) : ' ');
        }

        return string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
