using AnkiCreateCardLLM.Application;
using AnkiCreateCardLLM.Contracts;
using AnkiCreateCardLLM.Infrastructure;
using System.Net;

var tests = new (string Name, Func<Task> Run)[]
{
    ("AnkiConnect deckNames deserializes result array", AnkiConnectDeckNamesDeserializesResultArray),
    ("request content creates valid card markup", RequestContentCreatesValidMarkup),
    ("validation rejects sentence without target word", ValidationRejectsSentenceWithoutTargetWord),
    ("service creates setup resources and note", ServiceCreatesNote),
    ("service updates existing model template", ServiceUpdatesExistingModelTemplate),
    ("service creates batch one card at a time", ServiceCreatesBatchOneCardAtATime),
    ("service skips duplicate target word", ServiceSkipsDuplicateTargetWord),
    ("service queues card when Anki is unavailable", ServiceQueuesCardWhenAnkiUnavailable),
    ("search and delete call AnkiConnect", SearchAndDeleteCallAnki)
};

var failed = 0;
foreach (var test in tests)
{
    try
    {
        await test.Run();
        Console.WriteLine($"PASS {test.Name}");
    }
    catch (Exception ex)
    {
        failed++;
        Console.WriteLine($"FAIL {test.Name}: {ex.Message}");
    }
}

if (failed > 0)
{
    Environment.ExitCode = 1;
}

static async Task AnkiConnectDeckNamesDeserializesResultArray()
{
    const string json = """
    {
        "result": [
            "Default",
            "Mairo Vergara",
            "Tech Intermediate+",
            "Teste"
        ],
        "error": null
    }
    """;

    var client = new AnkiConnectClient(new StubHttpClientFactory(json));
    var decks = await client.DeckNamesAsync(CancellationToken.None);

    AssertEqual(4, decks.Count);
    AssertEqual("Default", decks[0]);
    AssertEqual("Tech Intermediate+", decks[2]);
    AssertContains("\"action\":\"deckNames\"", StubHttpMessageHandler.LastRequestBody);
    AssertContains("\"version\":6", StubHttpMessageHandler.LastRequestBody);
    AssertContains("\"params\":{}", StubHttpMessageHandler.LastRequestBody);
    AssertTrue(StubHttpMessageHandler.LastContentLength > 0, "AnkiConnect request must include a Content-Length.");
}

static async Task RequestContentCreatesValidMarkup()
{
    var anki = new FakeAnkiConnectClient();
    var service = CreateService(anki);

    await service.CreateCardAsync(SampleCard(), CancellationToken.None);

    var note = anki.AddedNotes.Single();
    AssertEqual("figure out", note.Fields["TargetWord"]);
    AssertFalse(note.Fields["Front"].Contains("{{tts", StringComparison.OrdinalIgnoreCase), "Front field must not contain Anki template syntax.");
    AssertContains("[sound:figure-out.mp3]<br><br>", note.Fields["Front"]);
    AssertContains("<b>figure out</b>", note.Fields["Front"]);
    AssertContains("[sound:figure-out.mp3]", note.Fields["Audio"]);
    AssertContains("descobrir, entender, resolver", note.Fields["Back"]);
    AssertEqual("figure-out.mp3", anki.StoredMedia.Single().FileName);
}

static Task ValidationRejectsSentenceWithoutTargetWord()
{
    AssertThrows<ArgumentException>(() => CardValidation.ValidateAndNormalize(SampleCard() with { Sentence = "I cannot solve this issue." }));
    return Task.CompletedTask;
}

static async Task ServiceCreatesNote()
{
    var anki = new FakeAnkiConnectClient();
    var service = CreateService(anki);
    var result = await service.CreateCardAsync(SampleCard(), CancellationToken.None);

    AssertTrue(result.Created, "Card should be created.");
    AssertEqual(1, anki.CreatedDecks.Count);
    AssertEqual(1, anki.CreatedModels.Count);
    AssertEqual(1, anki.AddedNotes.Count);
    AssertEqual("English Vocabulary - Intermediate+", anki.AddedNotes[0].DeckName);
}

static async Task ServiceSkipsDuplicateTargetWord()
{
    var anki = new FakeAnkiConnectClient();
    anki.FindNotesResults.Enqueue([42]);
    var service = CreateService(anki);
    var result = await service.CreateCardAsync(SampleCard(), CancellationToken.None);

    AssertFalse(result.Created, "Duplicate card should not be created.");
    AssertEqual(0, anki.AddedNotes.Count);
}

static async Task ServiceUpdatesExistingModelTemplate()
{
    var anki = new FakeAnkiConnectClient
    {
        ExistingModels = ["English Vocabulary Sentence"]
    };
    var service = CreateService(anki);

    await service.SetupAsync(CancellationToken.None);

    AssertEqual(0, anki.CreatedModels.Count);
    AssertEqual("English Vocabulary Sentence", anki.UpdatedModels.Single());
}

static async Task ServiceCreatesBatchOneCardAtATime()
{
    var anki = new FakeAnkiConnectClient();
    var service = CreateService(anki);

    var result = await service.CreateCardsAsync([
        SampleCard(),
        new CreateCardRequest(
            "come across",
            "I often come across useful debugging tips in newsletters.",
            "encontrar por acaso",
            "Usado quando você encontra algo sem estar procurando diretamente.",
            "Encontrei por acaso uma dica útil de depuração ontem.")
    ], CancellationToken.None);

    AssertEqual(2, result.Results.Count);
    AssertTrue(result.Results.All(item => item.Created), "All batch cards should be created.");
    AssertEqual(2, anki.AddedNotes.Count);
    AssertEqual(0, anki.AddNotesCalls);
}

static async Task ServiceQueuesCardWhenAnkiUnavailable()
{
    var anki = new FakeAnkiConnectClient
    {
        VersionException = new HttpRequestException("Connection refused")
    };
    var queue = new FakeOfflineCardQueue();
    var service = CreateService(anki, queue);

    var result = await service.CreateCardAsync(SampleCard(), CancellationToken.None);

    AssertFalse(result.Created, "Card should not be created while AnkiConnect is unavailable.");
    AssertTrue(result.Queued, "Card should be queued for later sync.");
    AssertEqual(1, queue.Pending.Count);
    AssertEqual(0, anki.AddedNotes.Count);
}

static async Task SearchAndDeleteCallAnki()
{
    var anki = new FakeAnkiConnectClient();
    anki.FindNotesResults.Enqueue([10, 20]);
    var service = CreateService(anki);

    var search = await service.SearchAsync("deck:test", CancellationToken.None);
    AssertEqual(2, search.NoteIds.Count);

    await service.DeleteAsync(10, CancellationToken.None);
    AssertEqual(10L, anki.DeletedNotes.Single());
}

static AnkiCardService CreateService(FakeAnkiConnectClient anki, FakeOfflineCardQueue? queue = null)
{
    return new AnkiCardService(
        new AlwaysOnlineAutomationService(),
        anki,
        new FakeAudioFileGenerator(),
        queue ?? new FakeOfflineCardQueue(),
        new AnkiOptions());
}

static CreateCardRequest SampleCard() => new(
    "figure out",
    "I can't figure out what's causing this issue.",
    "descobrir, entender, resolver",
    "Usado quando alguém tenta compreender ou solucionar algo.",
    "Não consigo descobrir o que está causando este problema.");

static void AssertEqual<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
    {
        throw new InvalidOperationException($"Expected '{expected}', got '{actual}'.");
    }
}

static void AssertContains(string expected, string actual)
{
    if (!actual.Contains(expected, StringComparison.Ordinal))
    {
        throw new InvalidOperationException($"Expected text to contain '{expected}'. Actual: {actual}");
    }
}

static void AssertTrue(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}

static void AssertFalse(bool condition, string message) => AssertTrue(!condition, message);

static void AssertThrows<T>(Action action) where T : Exception
{
    try
    {
        action();
    }
    catch (T)
    {
        return;
    }

    throw new InvalidOperationException($"Expected exception {typeof(T).Name}.");
}

sealed class AlwaysOnlineAutomationService : IAnkiAutomationService
{
    public Task<HealthResult> EnsureAnkiConnectOnlineAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new HealthResult(true, "ok"));
}

sealed class FakeAnkiConnectClient : IAnkiConnectClient
{
    public List<string> CreatedDecks { get; } = [];
    public List<string> CreatedModels { get; } = [];
    public List<string> UpdatedModels { get; } = [];
    public List<AnkiNote> AddedNotes { get; } = [];
    public List<long> DeletedNotes { get; } = [];
    public List<GeneratedAudioFile> StoredMedia { get; } = [];
    public int SyncCalls { get; private set; }
    public Queue<IReadOnlyList<long>> FindNotesResults { get; } = new();
    public int AddNotesCalls { get; private set; }
    public IReadOnlyList<string> ExistingModels { get; init; } = [];
    public Exception? VersionException { get; init; }

    public Task<int> VersionAsync(CancellationToken cancellationToken) =>
        VersionException is null ? Task.FromResult(6) : Task.FromException<int>(VersionException);
    public Task<IReadOnlyList<string>> DeckNamesAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<string>>([]);
    public Task CreateDeckAsync(string deckName, CancellationToken cancellationToken)
    {
        CreatedDecks.Add(deckName);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<string>> ModelNamesAsync(CancellationToken cancellationToken) => Task.FromResult(ExistingModels);
    public Task CreateModelAsync(string modelName, IReadOnlyList<string> fields, CancellationToken cancellationToken)
    {
        CreatedModels.Add(modelName);
        return Task.CompletedTask;
    }

    public Task UpdateModelTemplatesAsync(string modelName, CancellationToken cancellationToken)
    {
        UpdatedModels.Add(modelName);
        return Task.CompletedTask;
    }

    public Task<long> AddNoteAsync(AnkiNote note, CancellationToken cancellationToken)
    {
        AddedNotes.Add(note);
        return Task.FromResult(123L);
    }

    public Task<IReadOnlyList<long?>> AddNotesAsync(IReadOnlyList<AnkiNote> notes, CancellationToken cancellationToken)
    {
        AddNotesCalls++;
        AddedNotes.AddRange(notes);
        return Task.FromResult<IReadOnlyList<long?>>(notes.Select((_, index) => (long?)(index + 1)).ToArray());
    }

    public Task<IReadOnlyList<long>> FindNotesAsync(string query, CancellationToken cancellationToken)
    {
        return Task.FromResult(FindNotesResults.Count > 0 ? FindNotesResults.Dequeue() : []);
    }

    public Task DeleteNotesAsync(IReadOnlyList<long> noteIds, CancellationToken cancellationToken)
    {
        DeletedNotes.AddRange(noteIds);
        return Task.CompletedTask;
    }

    public Task StoreMediaFileAsync(string fileName, string dataBase64, CancellationToken cancellationToken)
    {
        StoredMedia.Add(new GeneratedAudioFile(fileName, dataBase64));
        return Task.CompletedTask;
    }

    public Task SyncAsync(CancellationToken cancellationToken)
    {
        SyncCalls++;
        return Task.CompletedTask;
    }
}

sealed class FakeOfflineCardQueue : IOfflineCardQueue
{
    public List<PendingCardResult> Pending { get; } = [];

    public Task<PendingCardResult> EnqueueAsync(CreateCardRequest request, string? error, CancellationToken cancellationToken)
    {
        var existing = Pending.FirstOrDefault(card =>
            card.Request.TargetWord.Equals(request.TargetWord, StringComparison.OrdinalIgnoreCase) ||
            card.Request.Sentence.Equals(request.Sentence, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            return Task.FromResult(existing);
        }

        var pending = new PendingCardResult(Guid.NewGuid().ToString("n"), DateTimeOffset.UtcNow, request, error);
        Pending.Add(pending);
        return Task.FromResult(pending);
    }

    public Task<IReadOnlyList<PendingCardResult>> GetAllAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PendingCardResult>>(Pending.ToArray());

    public Task RemoveAsync(string id, CancellationToken cancellationToken)
    {
        Pending.RemoveAll(card => card.Id == id);
        return Task.CompletedTask;
    }

    public Task UpdateErrorAsync(string id, string error, CancellationToken cancellationToken)
    {
        var index = Pending.FindIndex(card => card.Id == id);
        if (index >= 0)
        {
            Pending[index] = Pending[index] with { LastError = error };
        }

        return Task.CompletedTask;
    }
}

sealed class FakeAudioFileGenerator : IAudioFileGenerator
{
    public Task<GeneratedAudioFile> GenerateSentenceAudioAsync(string targetWord, string sentence, CancellationToken cancellationToken)
    {
        return Task.FromResult(new GeneratedAudioFile($"{targetWord.Replace(' ', '-')}.mp3", Convert.ToBase64String([1, 2, 3])));
    }
}

sealed class StubHttpClientFactory(string responseJson) : IHttpClientFactory
{
    public HttpClient CreateClient(string name) => new(new StubHttpMessageHandler(responseJson))
    {
        BaseAddress = new Uri("http://127.0.0.1:8765")
    };
}

sealed class StubHttpMessageHandler(string responseJson) : HttpMessageHandler
{
    public static string LastRequestBody { get; private set; } = "";
    public static long LastContentLength { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        LastRequestBody = request.Content?.ReadAsStringAsync(cancellationToken).GetAwaiter().GetResult() ?? "";
        LastContentLength = request.Content?.Headers.ContentLength ?? 0;

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson)
        });
    }
}
