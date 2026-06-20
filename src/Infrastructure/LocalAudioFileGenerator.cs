using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AnkiCreateCardLLM.Application;

namespace AnkiCreateCardLLM.Infrastructure;

public sealed partial class LocalAudioFileGenerator(AnkiOptions options) : IAudioFileGenerator
{
    public async Task<GeneratedAudioFile> GenerateSentenceAudioAsync(string targetWord, string sentence, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var baseFileName = BuildBaseFileName(targetWord, sentence);
        var tempId = Guid.NewGuid().ToString("n");
        var wavPath = Path.Combine(Path.GetTempPath(), $"{baseFileName}-{tempId}.wav");
        var outputFormat = NormalizeAudioFormat(options.AudioFormat);
        var outputFileName = $"{baseFileName}.{outputFormat}";
        var outputPath = outputFormat == "wav"
            ? wavPath
            : Path.Combine(Path.GetTempPath(), $"{baseFileName}-{tempId}.{outputFormat}");

        try
        {
            if (OperatingSystem.IsWindows())
            {
                GenerateWavWithSapi(sentence, wavPath);
            }
            else if (OperatingSystem.IsLinux())
            {
                await GenerateWavWithEspeakAsync(sentence, wavPath, cancellationToken);
            }
            else
            {
                throw new PlatformNotSupportedException("Audio generation is supported on Windows with SAPI and Linux with espeak-ng.");
            }

            if (outputFormat == "mp3")
            {
                await ConvertWavToMp3Async(wavPath, outputPath, cancellationToken);
            }

            var data = Convert.ToBase64String(await File.ReadAllBytesAsync(outputPath, cancellationToken));
            return new GeneratedAudioFile(outputFileName, data);
        }
        finally
        {
            TryDelete(wavPath);
            if (!outputPath.Equals(wavPath, StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(outputPath);
            }
        }
    }

    [SupportedOSPlatform("windows")]
    private static void GenerateWavWithSapi(string text, string path)
    {
        var voiceType = Type.GetTypeFromProgID("SAPI.SpVoice")
            ?? throw new InvalidOperationException("Windows SAPI voice COM component was not found.");
        var streamType = Type.GetTypeFromProgID("SAPI.SpFileStream")
            ?? throw new InvalidOperationException("Windows SAPI file stream COM component was not found.");
        var formatType = Type.GetTypeFromProgID("SAPI.SpAudioFormat")
            ?? throw new InvalidOperationException("Windows SAPI audio format COM component was not found.");

        dynamic voice = Activator.CreateInstance(voiceType)!;
        dynamic stream = Activator.CreateInstance(streamType)!;
        dynamic format = Activator.CreateInstance(formatType)!;

        // 22 = SAFT22kHz16BitMono. It is compact and works well for Anki sentence audio.
        format.Type = 22;
        stream.Format = format;
        stream.Open(path, 3, false);

        try
        {
            voice.AudioOutputStream = stream;
            voice.Rate = 0;
            voice.Volume = 100;
            voice.Speak(text);
        }
        finally
        {
            stream.Close();
        }
    }

    private static async Task GenerateWavWithEspeakAsync(string text, string path, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "espeak-ng",
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false
        };
        startInfo.ArgumentList.Add("-v");
        startInfo.ArgumentList.Add("en-us");
        startInfo.ArgumentList.Add("-s");
        startInfo.ArgumentList.Add("150");
        startInfo.ArgumentList.Add("-w");
        startInfo.ArgumentList.Add(path);
        startInfo.ArgumentList.Add(text);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Failed to start espeak-ng.");

        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        var stderr = await stderrTask;

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"espeak-ng failed with exit code {process.ExitCode}: {stderr}");
        }
    }

    private async Task ConvertWavToMp3Async(string wavPath, string mp3Path, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = string.IsNullOrWhiteSpace(options.FfmpegPath) ? "ffmpeg" : options.FfmpegPath,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false
        };
        startInfo.ArgumentList.Add("-y");
        startInfo.ArgumentList.Add("-hide_banner");
        startInfo.ArgumentList.Add("-loglevel");
        startInfo.ArgumentList.Add("error");
        startInfo.ArgumentList.Add("-i");
        startInfo.ArgumentList.Add(wavPath);
        startInfo.ArgumentList.Add("-codec:a");
        startInfo.ArgumentList.Add("libmp3lame");
        startInfo.ArgumentList.Add("-b:a");
        startInfo.ArgumentList.Add("64k");
        startInfo.ArgumentList.Add("-ar");
        startInfo.ArgumentList.Add("44100");
        startInfo.ArgumentList.Add("-ac");
        startInfo.ArgumentList.Add("1");
        startInfo.ArgumentList.Add(mp3Path);

        try
        {
            using var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("Failed to start ffmpeg.");

            var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            var stderr = await stderrTask;

            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException($"ffmpeg failed with exit code {process.ExitCode}: {stderr}");
            }
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new InvalidOperationException("MP3 audio generation requires ffmpeg. Install ffmpeg or set AUDIO_FORMAT=wav.", ex);
        }
    }

    private static string BuildBaseFileName(string targetWord, string sentence)
    {
        var slug = SlugRegex()
            .Replace(targetWord.Trim().ToLowerInvariant(), "-")
            .Trim('-');
        if (string.IsNullOrWhiteSpace(slug))
        {
            slug = "sentence";
        }

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sentence)))[..12].ToLowerInvariant();
        return $"anki-english-{slug}-{hash}";
    }

    private static string NormalizeAudioFormat(string? value)
    {
        var format = (value ?? "mp3").Trim().ToLowerInvariant();
        return format switch
        {
            "mp3" => "mp3",
            "wav" => "wav",
            _ => throw new InvalidOperationException($"Unsupported audio format '{value}'. Supported values: mp3, wav.")
        };
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Temp cleanup failure should not fail card creation after audio was read.
        }
    }

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex SlugRegex();
}
