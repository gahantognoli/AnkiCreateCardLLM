using System.Text.Json;
using AnkiCreateCardLLM.Application;
using AnkiCreateCardLLM.Contracts;

namespace AnkiCreateCardLLM.Infrastructure;

public sealed class FileOfflineCardQueue(AnkiOptions options) : IOfflineCardQueue
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private readonly SemaphoreSlim _lock = new(1, 1);

    public async Task<PendingCardResult> EnqueueAsync(CreateCardRequest request, string? error, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var cards = await ReadUnsafeAsync(cancellationToken);
            var existing = cards.FirstOrDefault(card =>
                card.Request.TargetWord.Equals(request.TargetWord, StringComparison.OrdinalIgnoreCase) ||
                card.Request.Sentence.Equals(request.Sentence, StringComparison.OrdinalIgnoreCase));

            if (existing is not null)
            {
                return existing with { LastError = error };
            }

            var pending = new PendingCardResult(
                Guid.NewGuid().ToString("n"),
                DateTimeOffset.UtcNow,
                request,
                error);

            cards.Add(pending);
            await WriteUnsafeAsync(cards, cancellationToken);
            return pending;
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<IReadOnlyList<PendingCardResult>> GetAllAsync(CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            return await ReadUnsafeAsync(cancellationToken);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task RemoveAsync(string id, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var cards = await ReadUnsafeAsync(cancellationToken);
            cards.RemoveAll(card => card.Id == id);
            await WriteUnsafeAsync(cards, cancellationToken);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task UpdateErrorAsync(string id, string error, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var cards = await ReadUnsafeAsync(cancellationToken);
            var index = cards.FindIndex(card => card.Id == id);
            if (index >= 0)
            {
                cards[index] = cards[index] with { LastError = error };
                await WriteUnsafeAsync(cards, cancellationToken);
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<List<PendingCardResult>> ReadUnsafeAsync(CancellationToken cancellationToken)
    {
        var path = GetQueuePath();
        if (!File.Exists(path))
        {
            return [];
        }

        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<List<PendingCardResult>>(stream, JsonOptions, cancellationToken) ?? [];
    }

    private async Task WriteUnsafeAsync(List<PendingCardResult> cards, CancellationToken cancellationToken)
    {
        var path = GetQueuePath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tempPath = path + ".tmp";
        await using (var stream = File.Create(tempPath))
        {
            await JsonSerializer.SerializeAsync(stream, cards, JsonOptions, cancellationToken);
        }

        File.Move(tempPath, path, overwrite: true);
    }

    private string GetQueuePath()
    {
        if (!string.IsNullOrWhiteSpace(options.PendingQueuePath))
        {
            return options.PendingQueuePath;
        }

        return Path.Combine(AppContext.BaseDirectory, "data", "pending-cards.json");
    }
}
