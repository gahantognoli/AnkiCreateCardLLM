using AnkiCreateCardLLM.Application;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AnkiCreateCardLLM.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddAnkiAutomation(this IServiceCollection services, IConfiguration configuration)
    {
        var ankiOptions = configuration.GetSection("Anki").Get<AnkiOptions>() ?? new AnkiOptions();
        ankiOptions.AnkiConnectUrl = configuration["ANKI_CONNECT_URL"] ?? ankiOptions.AnkiConnectUrl;
        ankiOptions.DeckName = configuration["DECK_NAME"] ?? ankiOptions.DeckName;
        ankiOptions.ModelName = configuration["MODEL_NAME"] ?? ankiOptions.ModelName;
        ankiOptions.AnkiExecutablePath = configuration["ANKI_EXECUTABLE_PATH"] ?? ankiOptions.AnkiExecutablePath;
        ankiOptions.AnkiLaunchTaskName = configuration["ANKI_LAUNCH_TASK_NAME"] ?? ankiOptions.AnkiLaunchTaskName;
        ankiOptions.PendingQueuePath = configuration["PENDING_QUEUE_PATH"] ?? ankiOptions.PendingQueuePath;
        if (bool.TryParse(configuration["OFFLINE_QUEUE_ENABLED"], out var offlineQueueEnabled))
        {
            ankiOptions.OfflineQueueEnabled = offlineQueueEnabled;
        }
        if (bool.TryParse(configuration["ANKI_SYNC_AFTER_CREATE"], out var syncAfterCreate))
        {
            ankiOptions.SyncAfterCreate = syncAfterCreate;
        }
        ankiOptions.AudioFormat = configuration["AUDIO_FORMAT"] ?? ankiOptions.AudioFormat;
        ankiOptions.FfmpegPath = configuration["FFMPEG_PATH"] ?? ankiOptions.FfmpegPath;
        if (int.TryParse(configuration["ANKI_STARTUP_TIMEOUT_SECONDS"], out var startupTimeoutSeconds))
        {
            ankiOptions.StartupTimeoutSeconds = startupTimeoutSeconds;
        }
        if (int.TryParse(configuration["PENDING_SYNC_INTERVAL_SECONDS"], out var pendingSyncIntervalSeconds))
        {
            ankiOptions.PendingSyncIntervalSeconds = pendingSyncIntervalSeconds;
        }

        services.AddSingleton(ankiOptions);
        services.AddSingleton<IAnkiCardService, AnkiCardService>();
        services.AddSingleton<IAnkiAutomationService, WindowsAnkiAutomationService>();
        services.AddSingleton<IAnkiConnectClient, AnkiConnectClient>();
        services.AddSingleton<IAudioFileGenerator, LocalAudioFileGenerator>();
        services.AddSingleton<IOfflineCardQueue, FileOfflineCardQueue>();
        services.AddHostedService<PendingCardSyncWorker>();

        services.AddHttpClient(AnkiConnectClient.HttpClientName, client =>
        {
            client.BaseAddress = new Uri(ankiOptions.AnkiConnectUrl);
            client.Timeout = TimeSpan.FromSeconds(10);
        });

        return services;
    }
}
