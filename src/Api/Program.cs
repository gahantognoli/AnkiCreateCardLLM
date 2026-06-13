using AnkiCreateCardLLM.Application;
using AnkiCreateCardLLM.Contracts;
using AnkiCreateCardLLM.Infrastructure;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseWindowsService(options =>
{
    options.ServiceName = "AnkiCreateCardLLM API";
});

builder.Configuration.AddEnvironmentVariables();
var openApiServerUrl = builder.Configuration["OpenApi:ServerUrl"]?.TrimEnd('/');

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Anki Create Card LLM API",
        Version = "v1",
        Description = "API para criar cards no Anki a partir de conteudo gerado pelo ChatGPT."
    });

    options.AddSecurityDefinition("ApiKey", new OpenApiSecurityScheme
    {
        Description = "Informe a chave da API no header X-Api-Key.",
        Name = "X-Api-Key",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.ApiKey,
        Scheme = "ApiKeyScheme"
    });

    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "ApiKey"
                },
                In = ParameterLocation.Header
            },
            []
        }
    });

    if (!string.IsNullOrWhiteSpace(openApiServerUrl))
    {
        options.AddServer(new OpenApiServer
        {
            Url = openApiServerUrl,
            Description = "Public API URL"
        });
    }
});
builder.Services.AddAnkiAutomation(builder.Configuration);

var configuredApiKey = Environment.GetEnvironmentVariable("ANKI_AUTOMATION_API_KEY")
    ?? builder.Configuration["Security:ApiKey"]
    ?? "";

var app = builder.Build();

app.UseSwagger(options =>
{
    options.PreSerializeFilters.Add((swagger, request) =>
    {
        if (!string.IsNullOrWhiteSpace(openApiServerUrl))
        {
            swagger.Servers = [new OpenApiServer { Url = openApiServerUrl, Description = "Public API URL" }];
            return;
        }

        swagger.Servers = [new OpenApiServer
        {
            Url = $"{request.Scheme}://{request.Host.Value}",
            Description = "Current request URL"
        }];
    });
});
app.UseSwaggerUI(options =>
{
    options.SwaggerEndpoint("/swagger/v1/swagger.json", "Anki Create Card LLM API v1");
    options.DocumentTitle = "Anki Create Card LLM API";
});

app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        var exception = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error;
        context.Response.StatusCode = exception is ArgumentException
            ? StatusCodes.Status400BadRequest
            : StatusCodes.Status500InternalServerError;

        await context.Response.WriteAsJsonAsync(new
        {
            error = exception?.Message ?? "Unexpected error."
        });
    });
});

app.Use(async (context, next) =>
{
    if (context.Request.Path == "/health" || context.Request.Path.StartsWithSegments("/swagger"))
    {
        await next();
        return;
    }

    if (string.IsNullOrWhiteSpace(configuredApiKey))
    {
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await context.Response.WriteAsJsonAsync(new { error = "ANKI_AUTOMATION_API_KEY is not configured." });
        return;
    }

    if (!context.Request.Headers.TryGetValue("X-Api-Key", out var apiKey) || apiKey != configuredApiKey)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await context.Response.WriteAsJsonAsync(new { error = "Invalid API key." });
        return;
    }

    await next();
});

app.MapGet("/health", () => Results.Ok(new HealthResult(true, "API is running.")))
    .WithName("Health")
    .WithTags("Health")
    .Produces<HealthResult>();

app.MapGet("/anki/health", async (IAnkiCardService cards, CancellationToken cancellationToken) =>
{
    var result = await cards.HealthAsync(cancellationToken);
    return result.Healthy ? Results.Ok(result) : Results.Problem(result.Message, statusCode: StatusCodes.Status503ServiceUnavailable);
})
    .WithName("AnkiHealth")
    .WithTags("Anki")
    .Produces<HealthResult>()
    .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

app.MapPost("/anki/setup", async (IAnkiCardService cards, CancellationToken cancellationToken) =>
{
    await cards.SetupAsync(cancellationToken);
    return Results.Ok(new { message = "Anki deck and note type are ready." });
})
    .WithName("SetupAnki")
    .WithTags("Anki");

app.MapPost("/anki/card", async (CreateCardRequest request, IAnkiCardService cards, CancellationToken cancellationToken) =>
{
    var result = await cards.CreateCardAsync(request, cancellationToken);
    return Results.Ok(result);
})
    .WithName("CreateCard")
    .WithTags("Cards")
    .Produces<CardCreationResult>();

app.MapPost("/anki/cards", async (CreateCardsRequest request, IAnkiCardService cards, CancellationToken cancellationToken) =>
{
    var result = await cards.CreateCardsAsync(request.Cards, cancellationToken);
    return Results.Ok(result);
})
    .WithName("CreateCards")
    .WithTags("Cards")
    .Produces<CardBatchCreationResult>();

app.MapPost("/anki/search", async (SearchCardsRequest request, IAnkiCardService cards, CancellationToken cancellationToken) =>
{
    var result = await cards.SearchAsync(request.Query, cancellationToken);
    return Results.Ok(result);
})
    .WithName("SearchCards")
    .WithTags("Cards")
    .Produces<CardSearchResult>();

app.MapGet("/anki/pending", async (IAnkiCardService cards, CancellationToken cancellationToken) =>
{
    var result = await cards.GetPendingAsync(cancellationToken);
    return Results.Ok(result);
})
    .WithName("GetPendingCards")
    .WithTags("Cards")
    .Produces<PendingCardsResult>();

app.MapPost("/anki/sync", async (IAnkiCardService cards, CancellationToken cancellationToken) =>
{
    var result = await cards.SyncPendingAsync(cancellationToken);
    return Results.Ok(result);
})
    .WithName("SyncPendingCards")
    .WithTags("Cards")
    .Produces<SyncPendingCardsResult>();

app.MapPost("/anki/delete", async (DeleteCardRequest request, IAnkiCardService cards, CancellationToken cancellationToken) =>
{
    var result = await cards.DeleteAsync(request.NoteId, cancellationToken);
    return Results.Ok(result);
})
    .WithName("DeleteCard")
    .WithTags("Cards")
    .Produces<DeleteCardResult>();

app.Run();

public partial class Program;
