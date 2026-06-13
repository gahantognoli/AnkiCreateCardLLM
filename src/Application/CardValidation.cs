using AnkiCreateCardLLM.Contracts;

namespace AnkiCreateCardLLM.Application;

public static class CardValidation
{
    public static string NormalizeTargetWord(string targetWord)
    {
        if (string.IsNullOrWhiteSpace(targetWord))
        {
            throw new ArgumentException("TargetWord is required.", nameof(targetWord));
        }

        var normalized = targetWord.Trim();
        if (normalized.Length > 80)
        {
            throw new ArgumentException("TargetWord must be 80 characters or fewer.", nameof(targetWord));
        }

        return normalized;
    }

    public static VocabularyCardParts ValidateAndNormalize(CreateCardRequest request)
    {
        var targetWord = NormalizeTargetWord(request.TargetWord);
        var sentence = Required(request.Sentence, nameof(request.Sentence), 240);
        var translation = Required(request.Translation, nameof(request.Translation), 240);
        var explanation = Required(request.Explanation, nameof(request.Explanation), 500);
        var sentenceTranslation = Required(request.SentenceTranslation, nameof(request.SentenceTranslation), 300);

        if (!sentence.Contains(targetWord, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Sentence must contain TargetWord exactly so the API can bold only the target word.", nameof(request.Sentence));
        }

        return new VocabularyCardParts(targetWord, sentence, translation, explanation, sentenceTranslation);
    }

    private static string Required(string value, string name, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException($"{name} is required.", name);
        }

        var normalized = value.Trim();
        if (normalized.Length > maxLength)
        {
            throw new ArgumentException($"{name} must be {maxLength} characters or fewer.", name);
        }

        return normalized;
    }

    public static void ValidateGeneratedCard(VocabularyCard card)
    {
        if (string.IsNullOrWhiteSpace(card.TargetWord) ||
            string.IsNullOrWhiteSpace(card.Sentence) ||
            string.IsNullOrWhiteSpace(card.Front) ||
            string.IsNullOrWhiteSpace(card.Back) ||
            string.IsNullOrWhiteSpace(card.Audio))
        {
            throw new InvalidOperationException("Generated card is incomplete.");
        }

        if (card.Front.Contains("{{tts", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Generated front must not contain Anki template directives. TTS belongs in the note type template.");
        }
    }
}
