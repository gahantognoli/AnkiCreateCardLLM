using System.Diagnostics;
using Microsoft.Win32;
using AnkiCreateCardLLM.Application;
using AnkiCreateCardLLM.Contracts;
using Microsoft.Extensions.Logging;

namespace AnkiCreateCardLLM.Infrastructure;

public sealed class WindowsAnkiAutomationService(
    IAnkiConnectClient ankiConnect,
    AnkiOptions options,
    ILogger<WindowsAnkiAutomationService> logger) : IAnkiAutomationService
{
    public async Task<HealthResult> EnsureAnkiConnectOnlineAsync(CancellationToken cancellationToken)
    {
        if (await CanConnectAsync(cancellationToken))
        {
            return new HealthResult(true, "AnkiConnect is online.");
        }

        logger.LogWarning("AnkiConnect is offline. Trying to start Anki.");
        var startResult = StartAnki();
        if (!startResult.Started)
        {
            return new HealthResult(false, startResult.Message);
        }

        var deadline = DateTimeOffset.UtcNow.AddSeconds(Math.Max(5, options.StartupTimeoutSeconds));
        while (DateTimeOffset.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            if (await CanConnectAsync(cancellationToken))
            {
                logger.LogInformation("AnkiConnect became available.");
                return new HealthResult(true, "AnkiConnect is online after starting Anki.");
            }
        }

        return new HealthResult(false, "AnkiConnect is offline after starting Anki. Confirm Anki finished opening, the profile is unlocked, and the AnkiConnect add-on is installed/enabled.");
    }

    private async Task<bool> CanConnectAsync(CancellationToken cancellationToken)
    {
        try
        {
            var version = await ankiConnect.VersionAsync(cancellationToken);
            logger.LogDebug("AnkiConnect version {Version} detected.", version);
            return version > 0;
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "AnkiConnect health check failed.");
            return false;
        }
    }

    private AnkiStartResult StartAnki()
    {
        try
        {
            var existing = Process.GetProcesses()
                .FirstOrDefault(process => process.ProcessName.StartsWith("anki", StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                logger.LogInformation("Anki process is already running. PID: {ProcessId}", existing.Id);
                return new AnkiStartResult(true, $"Anki is already running. PID: {existing.Id}");
            }

            if (TryRunAnkiLaunchTask(out var taskMessage))
            {
                logger.LogInformation("{Message}", taskMessage);
                return new AnkiStartResult(true, taskMessage);
            }

            var fileName = ResolveAnkiExecutable();
            var startInfo = new ProcessStartInfo
            {
                FileName = fileName,
                UseShellExecute = true
            };
            var workingDirectory = Path.GetDirectoryName(fileName);
            if (!string.IsNullOrWhiteSpace(workingDirectory))
            {
                startInfo.WorkingDirectory = workingDirectory;
            }

            var process = Process.Start(startInfo);
            logger.LogInformation("Anki start command issued using {FileName}.", fileName);
            return new AnkiStartResult(true, process is null ? $"Anki start command issued using {fileName}." : $"Anki start command issued using {fileName}. PID: {process.Id}");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to start Anki automatically.");
            return new AnkiStartResult(false, $"Failed to start Anki automatically: {ex.Message}. Configure ANKI_EXECUTABLE_PATH with the full path to anki.exe.");
        }
    }

    private bool TryRunAnkiLaunchTask(out string message)
    {
        message = "";
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(options.AnkiLaunchTaskName))
        {
            return false;
        }

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            startInfo.ArgumentList.Add("/Run");
            startInfo.ArgumentList.Add("/TN");
            startInfo.ArgumentList.Add(options.AnkiLaunchTaskName);

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return false;
            }

            var stdout = process.StandardOutput.ReadToEnd();
            var stderr = process.StandardError.ReadToEnd();
            process.WaitForExit(5000);

            if (process.ExitCode == 0)
            {
                message = $"Triggered Windows Scheduled Task '{options.AnkiLaunchTaskName}' to open Anki.";
                return true;
            }

            logger.LogWarning("Could not run Anki launch task {TaskName}. ExitCode={ExitCode}. Stdout={Stdout}. Stderr={Stderr}", options.AnkiLaunchTaskName, process.ExitCode, stdout, stderr);
            return false;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not trigger Anki launch task {TaskName}. Falling back to direct Process.Start.", options.AnkiLaunchTaskName);
            return false;
        }
    }

    private string ResolveAnkiExecutable()
    {
        if (!string.IsNullOrWhiteSpace(options.AnkiExecutablePath))
        {
            if (File.Exists(options.AnkiExecutablePath))
            {
                return options.AnkiExecutablePath;
            }

            logger.LogWarning("Configured Anki executable path does not exist: {AnkiExecutablePath}", options.AnkiExecutablePath);
        }

        var candidates = new List<string>
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Anki", "anki.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Anki", "anki.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Anki", "anki.exe")
        };

        candidates.AddRange(FindAnkiInstallLocationsFromRegistry());

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return "anki";
    }

    private IEnumerable<string> FindAnkiInstallLocationsFromRegistry()
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        return FindAnkiInstallLocationsFromRegistryCore();
    }

    private IEnumerable<string> FindAnkiInstallLocationsFromRegistryCore()
    {
        var uninstallRoots = new[]
        {
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
            @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
        };

        foreach (var root in uninstallRoots)
        {
#pragma warning disable CA1416
            using var key = Registry.LocalMachine.OpenSubKey(root);
#pragma warning restore CA1416
            if (key is null)
            {
                continue;
            }

#pragma warning disable CA1416
            foreach (var subKeyName in key.GetSubKeyNames())
#pragma warning restore CA1416
            {
#pragma warning disable CA1416
                using var subKey = key.OpenSubKey(subKeyName);
                var displayName = subKey?.GetValue("DisplayName") as string;
#pragma warning restore CA1416
                if (displayName is null || !displayName.Contains("Anki", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

#pragma warning disable CA1416
                var installLocation = subKey?.GetValue("InstallLocation") as string;
#pragma warning restore CA1416
                if (!string.IsNullOrWhiteSpace(installLocation))
                {
                    yield return Path.Combine(installLocation, "anki.exe");
                }
            }
        }
    }

    private sealed record AnkiStartResult(bool Started, string Message);
}
