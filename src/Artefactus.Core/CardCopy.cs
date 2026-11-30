using System.Globalization;
using System.Text;

namespace Artefactus.Core;

/// <summary>
/// The text of a card in the feed as its author writes it: the big word (<see cref="Headline"/>) and the short text under
/// it (<see cref="Description"/>). The limits are what a card shows without cutting, measured with the fonts of the window
/// (docs/card-text.md): one line of capitals for the word, three lines for the text.
/// </summary>
public static class CardCopy
{
    public const int MinHeadline = 2;
    public const int MaxHeadline = 16;
    public const int MaxHeadlineWords = 2;
    public const int MinDescription = 90;
    public const int MaxDescription = 160;
    public const int MinSentences = 2;
    public const int MaxSentences = 3;

    public const string HeadlineHint =
        "Name the subject in 1-2 words, 2-16 characters in all, e.g. 'Payments' for 'How to connect payments on example.org'. " +
        "Not the first word of the title, no question words, no punctuation.";

    public const string DescriptionHint =
        "Write 2 or 3 short sentences, 90-160 characters in all, saying what is inside; end each sentence with a full stop.";

    /// <summary>The big word, cleaned (one line, single spaces); refuses one that the card would cut.</summary>
    public static string Headline(string? value)
    {
        var clean = Collapse(value);
        if (clean.Length == 0) throw ArtefactusException.Invalid("The headline is empty.", HeadlineHint);
        var words = clean.Split(' ').Length;
        if (words > MaxHeadlineWords)
            throw ArtefactusException.Invalid($"The headline '{clean}' has {words} words; a card shows one or two.", HeadlineHint);
        var length = Length(clean);
        if (length < MinHeadline || length > MaxHeadline)
            throw ArtefactusException.Invalid(
                $"The headline '{clean}' has {length} characters; a card fits {MinHeadline}-{MaxHeadline}.", HeadlineHint);
        return clean;
    }

    /// <summary>The short text, cleaned (one paragraph, single spaces); refuses one that the card would cut or leave half empty.</summary>
    public static string Description(string? value)
    {
        var clean = Collapse(value);
        if (clean.Length == 0) throw ArtefactusException.Invalid("The description is empty.", DescriptionHint);
        var length = Length(clean);
        if (length < MinDescription || length > MaxDescription)
            throw ArtefactusException.Invalid(
                $"The description has {length} characters; a card shows {MinDescription}-{MaxDescription}.", DescriptionHint);
        var sentences = Sentences(clean);
        if (sentences < MinSentences || sentences > MaxSentences)
            throw ArtefactusException.Invalid(
                $"The description has {sentences} {(sentences == 1 ? "sentence" : "sentences")}; a card needs {MinSentences} or {MaxSentences}.",
                DescriptionHint);
        return clean;
    }

    /// <summary>
    /// How many sentences a text has. A sentence ends with a full stop, a question or an exclamation mark or an ellipsis at
    /// the end of the text or before a space and a capital letter, a digit or an opening quote; so "$1.20", "27.11.2026",
    /// "v1.2" and an abbreviation followed by a small letter do not end one.
    /// </summary>
    public static int Sentences(string text)
    {
        var count = 0;
        var open = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (IsEnd(c))
            {
                var after = i + 1;
                while (after < text.Length && (IsEnd(text[after]) || IsCloser(text[after]))) after++;
                if (IsWideEnd(c) || after == text.Length || StartsSentence(text, after))
                {
                    if (open) count++;
                    open = false;
                    i = after - 1;
                    continue;
                }
            }

            if (char.IsLetterOrDigit(c)) open = true;
        }

        return open ? count + 1 : count;
    }

    static bool IsEnd(char c) => c is '.' or '!' or '?' or '\u2026' || IsWideEnd(c);

    /// <summary>The marks of languages that write no space after a sentence.</summary>
    static bool IsWideEnd(char c) => c is '\u3002' or '\uFF01' or '\uFF1F';

    static bool IsCloser(char c) => c is '"' or '\'' or ')' or ']' or '\u00BB' or '\u201D' or '\u2019';

    static bool StartsSentence(string text, int at)
    {
        if (!char.IsWhiteSpace(text[at])) return false;
        while (at < text.Length && char.IsWhiteSpace(text[at])) at++;
        if (at == text.Length) return true;
        var c = text[at];
        // Letters without case (Chinese, Japanese, Arabic...) count as a start too.
        return char.IsDigit(c) || (char.IsLetter(c) && !char.IsLower(c)) ||
               c is '"' or '\'' or '(' or '[' or '\u00AB' or '\u201C' or '\u2018' or '\u2014' or '\u2013' or '$' or '#';
    }

    /// <summary>Trimmed, every run of white space (line breaks too) as one space, no control characters.</summary>
    static string Collapse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var text = new StringBuilder(value.Length);
        var space = false;
        foreach (var c in value.Trim())
        {
            if (char.IsWhiteSpace(c))
            {
                space = true;
                continue;
            }

            if (char.IsControl(c)) continue;
            if (space && text.Length > 0) text.Append(' ');
            space = false;
            text.Append(c);
        }

        return text.ToString();
    }

    /// <summary>Characters as a reader counts them (an emoji or a letter with an accent is one).</summary>
    static int Length(string text) => new StringInfo(text).LengthInTextElements;
}
