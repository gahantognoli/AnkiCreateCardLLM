using AnkiCreateCardLLM.Contracts;

namespace AnkiCreateCardLLM.Application;

public sealed class AnkiCardService(
    IAnkiAutomationService automation,
    IAnkiConnectClient anki,
    IAudioFileGenerator audioGenerator,
    IOfflineCardQueue offlineQueue,
    AnkiOptions options) : IAnkiCardService
{
    private static readonly string[] RequiredFields = ["TargetWord", "Front", "Back", "Audio"];

    public Task<HealthResult> HealthAsync(CancellationToken cancellationToken) =>
        automation.EnsureAnkiConnectOnlineAsync(cancellationToken);

    public async Task SetupAsync(CancellationToken cancellationToken)
    {
        await EnsureAnkiReadyAsync(cancellationToken);
        await EnsureAnkiSchemaAsync(cancellationToken);
    }

    public async Task<CardCreationResult> CreateCardAsync(CreateCardRequest request, CancellationToken cancellationToken)
    {
        var card = BuildCard(request);
        try
        {
            return await CreateCardOnlineAsync(card, !options.OfflineQueueEnabled, cancellationToken);
        }
        catch (Exception ex) when (IsAnkiUnavailable(ex))
        {
            if (!options.OfflineQueueEnabled)
            {
                throw;
            }

            var pending = await offlineQueue.EnqueueAsync(request, ex.Message, cancellationToken);
            return new CardCreationResult(
                card.TargetWord,
                false,
                null,
                $"Anki is unavailable. Card queued for later sync. PendingId: {pending.Id}",
                card,
                Queued: true);
        }
    }

    public async Task<CardBatchCreationResult> CreateCardsAsync(IReadOnlyList<CreateCardRequest> requests, CancellationToken cancellationToken)
    {
        if (requests.Count == 0)
        {
            throw new ArgumentException("At least one card is required.", nameof(requests));
        }

        var results = new List<CardCreationResult>();
        foreach (var request in requests)
        {
            results.Add(await CreateCardAsync(request, cancellationToken));
        }

        return new CardBatchCreationResult(results);
    }

    public async Task<CardSearchResult> SearchAsync(string query, CancellationToken cancellationToken)
    {
        await EnsureAnkiReadyAsync(cancellationToken);
        return new CardSearchResult(await anki.FindNotesAsync(query, cancellationToken));
    }

    public async Task<DeleteCardResult> DeleteAsync(long noteId, CancellationToken cancellationToken)
    {
        await EnsureAnkiReadyAsync(cancellationToken);
        await anki.DeleteNotesAsync([noteId], cancellationToken);
        return new DeleteCardResult(noteId, true, "Card deleted successfully.");
    }

    public async Task<PendingCardsResult> GetPendingAsync(CancellationToken cancellationToken)
    {
        return new PendingCardsResult(await offlineQueue.GetAllAsync(cancellationToken));
    }

    public async Task<SyncPendingCardsResult> SyncPendingAsync(CancellationToken cancellationToken)
    {
        var pendingCards = await offlineQueue.GetAllAsync(cancellationToken);
        if (pendingCards.Count == 0)
        {
            return new SyncPendingCardsResult(0, 0, []);
        }

        await anki.VersionAsync(cancellationToken);
        await EnsureAnkiSchemaAsync(cancellationToken);

        var results = new List<CardCreationResult>();
        var synced = 0;

        foreach (var pending in pendingCards)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var card = BuildCard(pending.Request);
            try
            {
                var result = await CreateCardOnlineAsync(card, allowAutoStart: false, cancellationToken);
                await offlineQueue.RemoveAsync(pending.Id, cancellationToken);
                results.Add(result);
                synced++;
            }
            catch (Exception ex) when (IsAnkiUnavailable(ex))
            {
                await offlineQueue.UpdateErrorAsync(pending.Id, ex.Message, cancellationToken);
                break;
            }
            catch (Exception ex)
            {
                await offlineQueue.UpdateErrorAsync(pending.Id, ex.Message, cancellationToken);
                results.Add(new CardCreationResult(card.TargetWord, false, null, $"Pending card sync failed: {ex.Message}", card));
            }
        }

        var remaining = (await offlineQueue.GetAllAsync(cancellationToken)).Count;
        return new SyncPendingCardsResult(synced, remaining, results);
    }

    private async Task EnsureAnkiReadyAsync(CancellationToken cancellationToken)
    {
        var health = await automation.EnsureAnkiConnectOnlineAsync(cancellationToken);
        if (!health.Healthy)
        {
            throw new InvalidOperationException(health.Message);
        }
    }

    private async Task EnsureAnkiSchemaAsync(CancellationToken cancellationToken)
    {
        var decks = await anki.DeckNamesAsync(cancellationToken);
        if (!decks.Contains(options.DeckName, StringComparer.OrdinalIgnoreCase))
        {
            await anki.CreateDeckAsync(options.DeckName, cancellationToken);
        }

        var models = await anki.ModelNamesAsync(cancellationToken);
        if (!models.Contains(options.ModelName, StringComparer.OrdinalIgnoreCase))
        {
            await anki.CreateModelAsync(options.ModelName, RequiredFields, cancellationToken);
        }
        else
        {
            await anki.UpdateModelTemplatesAsync(options.ModelName, cancellationToken);
        }
    }

    private async Task<CardCreationResult> CreateCardOnlineAsync(VocabularyCard card, bool allowAutoStart, CancellationToken cancellationToken)
    {
        if (allowAutoStart)
        {
            await SetupAsync(cancellationToken);
        }
        else
        {
            await anki.VersionAsync(cancellationToken);
            await EnsureAnkiSchemaAsync(cancellationToken);
        }

        if (await IsDuplicateAsync(card, cancellationToken))
        {
            return new CardCreationResult(card.TargetWord, false, null, "Card already exists by target word or sentence.", card);
        }

        card = await AttachAudioAsync(card, cancellationToken);
        var noteId = await anki.AddNoteAsync(ToNote(card), cancellationToken);
        if (options.SyncAfterCreate)
        {
            try
            {
                await anki.SyncAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                return new CardCreationResult(card.TargetWord, true, noteId, $"Card created successfully, but Anki sync failed: {ex.Message}", card);
            }
        }

        return new CardCreationResult(card.TargetWord, true, noteId, "Card created successfully.", card);
    }

    private static bool IsAnkiUnavailable(Exception ex)
    {
        return ex is HttpRequestException ||
            ex is TaskCanceledException ||
            ex is InvalidOperationException && ex.Message.Contains("AnkiConnect", StringComparison.OrdinalIgnoreCase) ||
            ex.Message.Contains("connection", StringComparison.OrdinalIgnoreCase) ||
            ex.Message.Contains("refused", StringComparison.OrdinalIgnoreCase) ||
            ex.Message.Contains("unavailable", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<bool> IsDuplicateAsync(VocabularyCard card, CancellationToken cancellationToken)
    {
        var targetMatches = await anki.FindNotesAsync($"deck:{Quote(options.DeckName)} TargetWord:{Quote(card.TargetWord)}", cancellationToken);
        if (targetMatches.Count > 0)
        {
            return true;
        }

        var sentenceMatches = await anki.FindNotesAsync($"deck:{Quote(options.DeckName)} Front:{Quote(card.Sentence)}", cancellationToken);
        return sentenceMatches.Count > 0;
    }

    private AnkiNote ToNote(VocabularyCard card) => new(
        options.DeckName,
        options.ModelName,
        new Dictionary<string, string>
        {
            ["TargetWord"] = card.TargetWord,
            ["Front"] = card.Front,
            ["Back"] = card.Back,
            ["Audio"] = card.Audio
        },
        ["chatgpt", "english", "vocabulary"]);

    private static VocabularyCard BuildCard(CreateCardRequest request)
    {
        var parts = CardValidation.ValidateAndNormalize(request);
        var card = new VocabularyCard(
            parts.TargetWord,
            parts.Sentence,
            parts.Translation,
            parts.Explanation,
            parts.SentenceTranslation,
            CardMarkup.BuildFront(parts.TargetWord, parts.Sentence),
            CardMarkup.BuildBack(parts),
            CardMarkup.CleanAudio(parts.Sentence));

        CardValidation.ValidateGeneratedCard(card);
        return card;
    }

    private async Task<VocabularyCard> AttachAudioAsync(VocabularyCard card, CancellationToken cancellationToken)
    {
        var audio = await audioGenerator.GenerateSentenceAudioAsync(card.TargetWord, card.Sentence, cancellationToken);
        await anki.StoreMediaFileAsync(audio.FileName, audio.DataBase64, cancellationToken);
        var soundMarkup = $"[sound:{audio.FileName}]";
        return card with
        {
            Front = $"{soundMarkup}<br><br>{card.Front}",
            Audio = soundMarkup
        };
    }

    private static string Quote(string value) => '"' + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + '"';
}
