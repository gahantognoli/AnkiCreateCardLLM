using AnkiCreateCardLLM.Contracts;

namespace AnkiCreateCardLLM.Application;

public interface IAnkiAutomationService
{
    Task<HealthResult> EnsureAnkiConnectOnlineAsync(CancellationToken cancellationToken);
}

public interface IAnkiConnectClient
{
    Task<int> VersionAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<string>> DeckNamesAsync(CancellationToken cancellationToken);
    Task CreateDeckAsync(string deckName, CancellationToken cancellationToken);
    Task<IReadOnlyList<string>> ModelNamesAsync(CancellationToken cancellationToken);
    Task CreateModelAsync(string modelName, IReadOnlyList<string> fields, CancellationToken cancellationToken);
    Task UpdateModelTemplatesAsync(string modelName, CancellationToken cancellationToken);
    Task<long> AddNoteAsync(AnkiNote note, CancellationToken cancellationToken);
    Task<IReadOnlyList<long?>> AddNotesAsync(IReadOnlyList<AnkiNote> notes, CancellationToken cancellationToken);
    Task<IReadOnlyList<long>> FindNotesAsync(string query, CancellationToken cancellationToken);
    Task DeleteNotesAsync(IReadOnlyList<long> noteIds, CancellationToken cancellationToken);
    Task StoreMediaFileAsync(string fileName, string dataBase64, CancellationToken cancellationToken);
    Task SyncAsync(CancellationToken cancellationToken);
}

public interface IAudioFileGenerator
{
    Task<GeneratedAudioFile> GenerateSentenceAudioAsync(string targetWord, string sentence, CancellationToken cancellationToken);
}

public interface IOfflineCardQueue
{
    Task<PendingCardResult> EnqueueAsync(CreateCardRequest request, string? error, CancellationToken cancellationToken);
    Task<IReadOnlyList<PendingCardResult>> GetAllAsync(CancellationToken cancellationToken);
    Task RemoveAsync(string id, CancellationToken cancellationToken);
    Task UpdateErrorAsync(string id, string error, CancellationToken cancellationToken);
}

public interface IAnkiCardService
{
    Task<HealthResult> HealthAsync(CancellationToken cancellationToken);
    Task SetupAsync(CancellationToken cancellationToken);
    Task<CardCreationResult> CreateCardAsync(CreateCardRequest request, CancellationToken cancellationToken);
    Task<CardBatchCreationResult> CreateCardsAsync(IReadOnlyList<CreateCardRequest> requests, CancellationToken cancellationToken);
    Task<CardSearchResult> SearchAsync(string query, CancellationToken cancellationToken);
    Task<DeleteCardResult> DeleteAsync(long noteId, CancellationToken cancellationToken);
    Task<PendingCardsResult> GetPendingAsync(CancellationToken cancellationToken);
    Task<SyncPendingCardsResult> SyncPendingAsync(CancellationToken cancellationToken);
}

public sealed record AnkiNote(string DeckName, string ModelName, IReadOnlyDictionary<string, string> Fields, IReadOnlyList<string> Tags);

public sealed record GeneratedAudioFile(string FileName, string DataBase64);
