using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using AnkiCreateCardLLM.Contracts;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddEnvironmentVariables();

var apiBaseUrl = builder.Configuration["Api:BaseUrl"] ?? Environment.GetEnvironmentVariable("ANKI_API_BASE_URL") ?? "http://localhost:5080";
var apiKey = builder.Configuration["Api:ApiKey"] ?? Environment.GetEnvironmentVariable("ANKI_AUTOMATION_API_KEY") ?? "";

builder.Services.AddHttpClient("AnkiApi", client =>
{
    client.BaseAddress = new Uri(apiBaseUrl.TrimEnd('/') + "/");
    client.DefaultRequestHeaders.Add("X-Api-Key", apiKey);
    client.Timeout = TimeSpan.FromSeconds(90);
});

var app = builder.Build();

app.MapGet("/health", () => Results.Ok(new { healthy = true, message = "MCP server is running." }));

app.MapPost("/mcp", async (JsonRpcRequest request, IHttpClientFactory httpClientFactory, CancellationToken cancellationToken) =>
{
    try
    {
        var result = request.Method switch
        {
            "initialize" => InitializeResult(),
            "tools/list" => ToolsListResult(),
            "tools/call" => await CallToolAsync(request.Params, httpClientFactory.CreateClient("AnkiApi"), cancellationToken),
            _ => throw new InvalidOperationException($"Unsupported MCP method '{request.Method}'.")
        };

        return Results.Json(new JsonRpcResponse(request.Id, result, null));
    }
    catch (Exception ex)
    {
        return Results.Json(new JsonRpcResponse(request.Id, null, new JsonRpcError(-32000, ex.Message)));
    }
});

app.Run();

static object InitializeResult() => new
{
    protocolVersion = "2025-03-26",
    serverInfo = new { name = "anki-create-card-llm", version = "1.0.0" },
    capabilities = new { tools = new { } }
};

static object ToolsListResult() => new
{
    tools = new object[]
    {
        Tool("create_card", "Create one English vocabulary Anki card from complete card content.", new
        {
            targetWord = "figure out",
            sentence = "I can't figure out what's causing this issue.",
            translation = "descobrir, entender, resolver",
            explanation = "Usado quando alguém tenta compreender ou solucionar algo.",
            sentenceTranslation = "Não consigo descobrir o que está causando este problema."
        }),
        Tool("create_cards", "Create multiple English vocabulary Anki cards from complete card content.", new
        {
            cards = new[]
            {
                new
                {
                    targetWord = "come across",
                    sentence = "I came across a useful debugging tip yesterday.",
                    translation = "encontrar por acaso",
                    explanation = "Usado quando você encontra algo sem estar procurando diretamente.",
                    sentenceTranslation = "Encontrei por acaso uma dica útil de depuração ontem."
                }
            }
        }),
        Tool("search_cards", "Search Anki notes using an Anki query.", new { query = "deck:\"English Vocabulary - Intermediate+\" TargetWord:\"figure out\"" }),
        Tool("pending_cards", "List cards queued while Anki was unavailable.", new { }),
        Tool("sync_pending_cards", "Try to sync queued cards after Anki Desktop is open.", new { }),
        Tool("delete_card", "Delete one Anki note by note id.", new { noteId = 123456789 }),
        Tool("health", "Check API health and report AnkiConnect status if available.", new { })
    }
};

static object Tool(string name, string description, object example) => new
{
    name,
    description,
    inputSchema = new
    {
        type = "object",
        properties = JsonSerializer.Deserialize<JsonObject>(JsonSerializer.Serialize(example))!.ToDictionary(
            pair => pair.Key,
            pair => new { type = pair.Value is JsonArray ? "array" : pair.Value is JsonValue value && value.TryGetValue<long>(out _) ? "integer" : "string" }),
        required = JsonSerializer.Deserialize<JsonObject>(JsonSerializer.Serialize(example))!.Select(pair => pair.Key).ToArray()
    }
};

static async Task<object> CallToolAsync(JsonElement? parameters, HttpClient api, CancellationToken cancellationToken)
{
    if (parameters is null)
    {
        throw new InvalidOperationException("Missing tool call parameters.");
    }

    var name = parameters.Value.GetProperty("name").GetString() ?? throw new InvalidOperationException("Missing tool name.");
    var args = parameters.Value.TryGetProperty("arguments", out var argsElement) ? argsElement : default;

    object? apiResult = name switch
    {
        "create_card" => await PostAsync<CardCreationResult>(api, "anki/card", GetCardRequest(argsElement), cancellationToken),
        "create_cards" => await PostAsync<CardBatchCreationResult>(api, "anki/cards", new CreateCardsRequest(GetCardRequests(argsElement, "cards")), cancellationToken),
        "search_cards" => await PostAsync<CardSearchResult>(api, "anki/search", new SearchCardsRequest(GetString(argsElement, "query")), cancellationToken),
        "pending_cards" => await GetAsync<PendingCardsResult>(api, "anki/pending", cancellationToken),
        "sync_pending_cards" => await PostAsync<SyncPendingCardsResult>(api, "anki/sync", new { }, cancellationToken),
        "delete_card" => await PostAsync<DeleteCardResult>(api, "anki/delete", new DeleteCardRequest(GetInt64(argsElement, "noteId")), cancellationToken),
        "health" => await GetHealthAsync(api, cancellationToken),
        _ => throw new InvalidOperationException($"Unsupported tool '{name}'.")
    };

    return new
    {
        content = new[]
        {
            new { type = "text", text = JsonSerializer.Serialize(apiResult, new JsonSerializerOptions { WriteIndented = true }) }
        }
    };
}

static async Task<T> GetAsync<T>(HttpClient api, string path, CancellationToken cancellationToken)
{
    using var response = await api.GetAsync(path, cancellationToken);
    var text = await response.Content.ReadAsStringAsync(cancellationToken);
    if (!response.IsSuccessStatusCode)
    {
        throw new InvalidOperationException($"API returned {(int)response.StatusCode}: {text}");
    }

    return JsonSerializer.Deserialize<T>(text, new JsonSerializerOptions(JsonSerializerDefaults.Web))
        ?? throw new InvalidOperationException("API returned empty JSON.");
}

static async Task<object> GetHealthAsync(HttpClient api, CancellationToken cancellationToken)
{
    var apiHealth = await GetAsync<HealthResult>(api, "health", cancellationToken);
    using var ankiResponse = await api.GetAsync("anki/health", cancellationToken);
    var ankiText = await ankiResponse.Content.ReadAsStringAsync(cancellationToken);

    return new
    {
        api = apiHealth,
        ankiStatusCode = (int)ankiResponse.StatusCode,
        anki = TryDeserializeJson(ankiText)
    };
}

static object? TryDeserializeJson(string text)
{
    if (string.IsNullOrWhiteSpace(text))
    {
        return null;
    }

    try
    {
        return JsonSerializer.Deserialize<JsonObject>(text, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }
    catch
    {
        return text;
    }
}

static async Task<T> PostAsync<T>(HttpClient api, string path, object body, CancellationToken cancellationToken)
{
    using var response = await api.PostAsJsonAsync(path, body, cancellationToken);
    var text = await response.Content.ReadAsStringAsync(cancellationToken);
    if (!response.IsSuccessStatusCode)
    {
        throw new InvalidOperationException($"API returned {(int)response.StatusCode}: {text}");
    }

    return JsonSerializer.Deserialize<T>(text, new JsonSerializerOptions(JsonSerializerDefaults.Web))
        ?? throw new InvalidOperationException("API returned empty JSON.");
}

static string GetString(JsonElement element, string property) =>
    element.TryGetProperty(property, out var value) ? value.GetString() ?? "" : "";

static long GetInt64(JsonElement element, string property) =>
    element.TryGetProperty(property, out var value) ? value.GetInt64() : 0;

static CreateCardRequest GetCardRequest(JsonElement element) => new(
    GetString(element, "targetWord"),
    GetString(element, "sentence"),
    GetString(element, "translation"),
    GetString(element, "explanation"),
    GetString(element, "sentenceTranslation"));

static IReadOnlyList<CreateCardRequest> GetCardRequests(JsonElement element, string property) =>
    element.TryGetProperty(property, out var value)
        ? value.EnumerateArray().Select(GetCardRequest).ToArray()
        : [];

public sealed record JsonRpcRequest(string Jsonrpc, JsonElement? Id, string Method, JsonElement? Params);
public sealed record JsonRpcResponse(JsonElement? Id, object? Result, JsonRpcError? Error)
{
    public string Jsonrpc { get; init; } = "2.0";
}
public sealed record JsonRpcError(int Code, string Message);
