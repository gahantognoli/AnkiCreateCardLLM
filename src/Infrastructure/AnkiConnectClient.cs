using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AnkiCreateCardLLM.Application;

namespace AnkiCreateCardLLM.Infrastructure;

public sealed class AnkiConnectClient(IHttpClientFactory httpClientFactory) : IAnkiConnectClient
{
    public const string HttpClientName = "AnkiConnect";
    private const string CardTemplateName = "Vocabulary Sentence";
    private const string FrontTemplate = "{{Front}}";
    private const string BackTemplate = "{{FrontSide}}<hr id=answer>{{Back}}";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public Task<int> VersionAsync(CancellationToken cancellationToken) =>
        InvokeAsync<int>("version", null, cancellationToken);

    public Task<IReadOnlyList<string>> DeckNamesAsync(CancellationToken cancellationToken) =>
        InvokeAsync<IReadOnlyList<string>>("deckNames", null, cancellationToken);

    public Task CreateDeckAsync(string deckName, CancellationToken cancellationToken) =>
        InvokeAsync<object?>("createDeck", new { deck = deckName }, cancellationToken);

    public Task<IReadOnlyList<string>> ModelNamesAsync(CancellationToken cancellationToken) =>
        InvokeAsync<IReadOnlyList<string>>("modelNames", null, cancellationToken);

    public Task CreateModelAsync(string modelName, IReadOnlyList<string> fields, CancellationToken cancellationToken)
    {
        var parameters = new
        {
            modelName,
            inOrderFields = fields,
            css = ".card { font-family: arial; font-size: 22px; text-align: left; color: #1f2933; background-color: white; line-height: 1.45; }",
            cardTemplates = new[]
            {
                new
                {
                    Name = CardTemplateName,
                    Front = FrontTemplate,
                    Back = BackTemplate
                }
            }
        };

        return InvokeAsync<object?>("createModel", parameters, cancellationToken);
    }

    public Task UpdateModelTemplatesAsync(string modelName, CancellationToken cancellationToken)
    {
        var parameters = new
        {
            model = new
            {
                name = modelName,
                templates = new Dictionary<string, object>
                {
                    [CardTemplateName] = new
                    {
                        Front = FrontTemplate,
                        Back = BackTemplate
                    }
                }
            }
        };

        return InvokeAsync<object?>("updateModelTemplates", parameters, cancellationToken);
    }

    public Task<long> AddNoteAsync(AnkiNote note, CancellationToken cancellationToken) =>
        InvokeAsync<long>("addNote", new { note = ToAnkiNote(note) }, cancellationToken);

    public Task<IReadOnlyList<long?>> AddNotesAsync(IReadOnlyList<AnkiNote> notes, CancellationToken cancellationToken) =>
        InvokeAsync<IReadOnlyList<long?>>("addNotes", new { notes = notes.Select(ToAnkiNote).ToArray() }, cancellationToken);

    public Task<IReadOnlyList<long>> FindNotesAsync(string query, CancellationToken cancellationToken) =>
        InvokeAsync<IReadOnlyList<long>>("findNotes", new { query }, cancellationToken);

    public Task DeleteNotesAsync(IReadOnlyList<long> noteIds, CancellationToken cancellationToken) =>
        InvokeAsync<object?>("deleteNotes", new { notes = noteIds }, cancellationToken);

    public Task StoreMediaFileAsync(string fileName, string dataBase64, CancellationToken cancellationToken) =>
        InvokeAsync<object?>("storeMediaFile", new { filename = fileName, data = dataBase64 }, cancellationToken);

    public Task SyncAsync(CancellationToken cancellationToken) =>
        InvokeAsync<object?>("sync", null, cancellationToken);

    private async Task<T> InvokeAsync<T>(string action, object? parameters, CancellationToken cancellationToken)
    {
        var client = httpClientFactory.CreateClient(HttpClientName);
        var requestBody = JsonSerializer.Serialize(new AnkiConnectRequest(action, 6, parameters ?? new { }), JsonOptions);
        using var content = new StringContent(requestBody, Encoding.UTF8, "application/json");
        content.Headers.ContentLength = Encoding.UTF8.GetByteCount(requestBody);

        using var response = await client.PostAsync("/", content, cancellationToken);
        var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"AnkiConnect HTTP error on '{action}': {(int)response.StatusCode} {responseBody}");
        }

        using var document = JsonDocument.Parse(responseBody);
        var root = document.RootElement;

        if (root.TryGetProperty("error", out var errorElement) && errorElement.ValueKind != JsonValueKind.Null)
        {
            throw new InvalidOperationException($"AnkiConnect error on '{action}': {errorElement.GetString()}");
        }

        if (!root.TryGetProperty("result", out var resultElement))
        {
            throw new InvalidOperationException(
                $"AnkiConnect response for '{action}' does not contain a result property. " +
                "This usually means AnkiConnect received an empty or non-RPC request body. " +
                $"Request: {requestBody}. Response: {responseBody}");
        }

        if (resultElement.ValueKind == JsonValueKind.Null)
        {
            return default!;
        }

        return resultElement.Deserialize<T>(JsonOptions)
            ?? throw new InvalidOperationException($"AnkiConnect result for '{action}' could not be deserialized as {typeof(T).Name}. Response: {responseBody}");
    }

    private static object ToAnkiNote(AnkiNote note) => new
    {
        deckName = note.DeckName,
        modelName = note.ModelName,
        fields = note.Fields,
        options = new
        {
            allowDuplicate = false,
            duplicateScope = "deck",
            duplicateScopeOptions = new
            {
                deckName = note.DeckName,
                checkChildren = false,
                checkAllModels = false
            }
        },
        tags = note.Tags
    };

    private sealed record AnkiConnectRequest(string Action, int Version, object? Params);
}
