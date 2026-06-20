namespace AnkiCreateCardLLM.Application;

public sealed class AnkiOptions
{
    public string DeckName { get; set; } = "English Vocabulary - Intermediate+";
    public string ModelName { get; set; } = "English Vocabulary Sentence";
    public string AnkiConnectUrl { get; set; } = "http://127.0.0.1:8765";
    public string? AnkiExecutablePath { get; set; }
    public string AnkiLaunchTaskName { get; set; } = "AnkiCreateCardLLMOpenAnki";
    public int StartupTimeoutSeconds { get; set; } = 30;
    public bool OfflineQueueEnabled { get; set; } = true;
    public string PendingQueuePath { get; set; } = "";
    public int PendingSyncIntervalSeconds { get; set; } = 60;
    public bool SyncAfterCreate { get; set; } = true;
    public string AudioFormat { get; set; } = "mp3";
    public string FfmpegPath { get; set; } = "ffmpeg";
}

public sealed class ApiSecurityOptions
{
    public string ApiKey { get; set; } = "";
}
