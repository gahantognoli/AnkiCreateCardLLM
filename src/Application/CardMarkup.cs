using System.Net;
using System.Text.RegularExpressions;

namespace AnkiCreateCardLLM.Application;

public static partial class CardMarkup
{
    public static string BuildFront(string targetWord, string sentence)
    {
        var escapedSentence = WebUtility.HtmlEncode(sentence);
        var escapedTarget = WebUtility.HtmlEncode(targetWord);
        var frontSentence = Regex.Replace(
            escapedSentence,
            Regex.Escape(escapedTarget),
            match => $"<b>{match.Value}</b>",
            RegexOptions.IgnoreCase,
            TimeSpan.FromMilliseconds(100));

        return frontSentence;
    }

    public static string BuildBack(VocabularyCardParts parts)
    {
        return string.Join("<br><br>", new[]
        {
            WebUtility.HtmlEncode(parts.TargetWord),
            WebUtility.HtmlEncode(parts.Translation),
            WebUtility.HtmlEncode(parts.Explanation),
            WebUtility.HtmlEncode(parts.SentenceTranslation)
        });
    }

    public static string CleanAudio(string sentence) => HtmlTagRegex().Replace(sentence, "").Trim();

    [GeneratedRegex("<.*?>")]
    private static partial Regex HtmlTagRegex();
}

public sealed record VocabularyCardParts(string TargetWord, string Sentence, string Translation, string Explanation, string SentenceTranslation);
