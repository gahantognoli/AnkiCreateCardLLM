namespace AnkiCreateCardLLM.Contracts;

public sealed record CreateCardRequest(
    string TargetWord,
    string Sentence,
    string Translation,
    string Explanation,
    string SentenceTranslation);

public sealed record CreateCardsRequest(IReadOnlyList<CreateCardRequest> Cards);
public sealed record SearchCardsRequest(string Query);
public sealed record DeleteCardRequest(long NoteId);

public sealed record VocabularyCard(
    string TargetWord,
    string Sentence,
    string Translation,
    string Explanation,
    string SentenceTranslation,
    string Front,
    string Back,
    string Audio);

public sealed record CardCreationResult(string TargetWord, bool Created, long? NoteId, string Message, VocabularyCard? Card, bool Queued = false);
public sealed record CardBatchCreationResult(IReadOnlyList<CardCreationResult> Results);
public sealed record CardSearchResult(IReadOnlyList<long> NoteIds);
public sealed record DeleteCardResult(long NoteId, bool Deleted, string Message);
public sealed record HealthResult(bool Healthy, string Message);
public sealed record PendingCardResult(string Id, DateTimeOffset CreatedAt, CreateCardRequest Request, string? LastError);
public sealed record PendingCardsResult(IReadOnlyList<PendingCardResult> Cards);
public sealed record SyncPendingCardsResult(int Synced, int Remaining, IReadOnlyList<CardCreationResult> Results);
