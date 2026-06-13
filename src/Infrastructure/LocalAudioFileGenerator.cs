using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AnkiCreateCardLLM.Application;

namespace AnkiCreateCardLLM.Infrastructure;

public sealed partial class LocalAudioFileGenerator : IAudioFileGenerator
{
    public async Task<GeneratedAudioFile> GenerateSentenceAudioAsync(string targetWord, string sentence, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var fileName = BuildFileName(targetWord, sentence);
        var path = Path.Combine(Path.GetTempPath(), fileName);

        try
        {
            if (OperatingSystem.IsWindows())
            {
                GenerateWavWithSapi(sentence, path);
            }
            else if (OperatingSystem.IsLinux())
            {
                await GenerateWavWithEspeakAsync(sentence, path, cancellationToken);
            }
            else
            {
                throw new PlatformNotSupportedException("Audio generation is supported on Windows with SAPI and Linux with espeak-ng.");
            }

            var data = Convert.ToBase64String(await File.ReadAllBytesAsync(path, cancellationToken));
            return new GeneratedAudioFile(fileName, data);
        }
        finally
        {
            TryDelete(path);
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

    private static string BuildFileName(string targetWord, string sentence)
    {
        var slug = SlugRegex()
            .Replace(targetWord.Trim().ToLowerInvariant(), "-")
            .Trim('-');
        if (string.IsNullOrWhiteSpace(slug))
        {
            slug = "sentence";
        }

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sentence)))[..12].ToLowerInvariant();
        return $"anki-english-{slug}-{hash}.wav";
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
