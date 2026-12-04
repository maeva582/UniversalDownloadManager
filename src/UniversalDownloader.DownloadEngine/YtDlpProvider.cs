using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using UniversalDownloader.Core.Enums;
using UniversalDownloader.Core.Interfaces;
using UniversalDownloader.Core.Models;

namespace UniversalDownloader.DownloadEngine;

/// <summary>
/// Uses the separately installed yt-dlp executable for supported media pages.
/// Deno is supplied as yt-dlp's JavaScript runtime when it is available.
/// </summary>
public sealed class YtDlpProvider : IDownloadProvider
{
    private static readonly HashSet<string> SupportedHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "youtube.com", "youtu.be", "youtube-nocookie.com",
        "facebook.com", "fb.watch", "instagram.com", "tiktok.com",
        "vimeo.com", "dailymotion.com", "reddit.com", "x.com", "twitter.com",
    };

    private readonly string? _ytDlpPath;
    private readonly string? _denoPath;

    public string Name => "yt-dlp supported media pages";

    public YtDlpProvider(string? ytDlpPath = null, string? denoPath = null)
    {
        _ytDlpPath = ResolveExecutable(ytDlpPath, "yt-dlp.exe", "yt-dlp");
        _denoPath = ResolveExecutable(denoPath, "deno.exe", "deno");
    }

    public bool CanHandle(Uri uri)
    {
        var host = uri.Host;
        return uri.Scheme is "http" or "https" &&
               SupportedHosts.Any(domain =>
                   host.Equals(domain, StringComparison.OrdinalIgnoreCase) ||
                   host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase));
    }

    public async Task StartAsync(DownloadItem item, CancellationToken token)
    {
        if (_ytDlpPath is null)
        {
            Fail(item, "yt-dlp.exe est introuvable. Place-le dans le dossier de l'application ou installe-le dans le PATH Windows.");
            return;
        }

        if (Uri.TryCreate(item.Url, UriKind.Absolute, out var uri) &&
            (uri.Host.Equals("youtube.com", StringComparison.OrdinalIgnoreCase) ||
             uri.Host.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase) ||
             uri.Host.Equals("youtu.be", StringComparison.OrdinalIgnoreCase)) &&
            _denoPath is null)
        {
            Fail(item, "Deno est introuvable. Installe deno.exe ou place-le dans le dossier de l'application pour activer le moteur YouTube de yt-dlp.");
            return;
        }

        var directory = Path.GetDirectoryName(Path.GetFullPath(item.DestinationPath))!;
        Directory.CreateDirectory(directory);
        var outputTemplate = item.DestinationPath + ".%(ext)s";
        var startInfo = new ProcessStartInfo
        {
            FileName = _ytDlpPath,
            WorkingDirectory = directory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };

        startInfo.ArgumentList.Add("--newline");
        startInfo.ArgumentList.Add("--no-playlist");
        startInfo.ArgumentList.Add("--windows-filenames");
        startInfo.ArgumentList.Add("--no-overwrites");
        startInfo.ArgumentList.Add("--progress-template");
        startInfo.ArgumentList.Add("download:%(progress._percent_str)s|%(progress._total_bytes_estimate)s|%(progress._downloaded_bytes)s|%(progress._speed)s");
        startInfo.ArgumentList.Add("--print");
        startInfo.ArgumentList.Add("after_move:filepath");
        startInfo.ArgumentList.Add("--output");
        startInfo.ArgumentList.Add(outputTemplate);
        startInfo.ArgumentList.Add("--remote-components");
        startInfo.ArgumentList.Add("ejs:github");
        if (_denoPath is not null)
        {
            startInfo.ArgumentList.Add("--js-runtimes");
            startInfo.ArgumentList.Add($"deno:{_denoPath}");
        }
        startInfo.ArgumentList.Add(item.Url);

        try
        {
            using var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
            if (!process.Start())
            {
                Fail(item, "yt-dlp n'a pas pu démarrer.");
                return;
            }

            string? outputPath = null;
            var stdoutTask = ReadOutputAsync(process, item, value => outputPath = value, token);
            var stderrTask = process.StandardError.ReadToEndAsync(token);
            try
            {
                await process.WaitForExitAsync(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
                throw;
            }

            await stdoutTask.ConfigureAwait(false);
            var errorOutput = await stderrTask.ConfigureAwait(false);
            if (process.ExitCode != 0)
            {
                var detail = LastUsefulLine(errorOutput);
                Fail(item, string.IsNullOrWhiteSpace(detail)
                    ? $"yt-dlp a échoué (code {process.ExitCode}). Vérifie que le lien est accessible et que yt-dlp est à jour."
                    : $"yt-dlp : {detail}");
                return;
            }

            if (string.IsNullOrWhiteSpace(outputPath) || !File.Exists(outputPath))
            {
                Fail(item, "yt-dlp a terminé, mais le fichier téléchargé est introuvable. Vérifie les permissions du dossier.");
                return;
            }

            item.DestinationPath = outputPath;
            item.FileName = Path.GetFileName(outputPath);
            item.TotalBytes = new FileInfo(outputPath).Length;
            item.DownloadedBytes = item.TotalBytes.Value;
            item.BytesPerSecond = 0;
            item.ErrorMessage = null;
            item.Status = DownloadStatus.Completed;
        }
        catch (OperationCanceledException)
        {
            item.BytesPerSecond = 0;
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Fail(item, $"Erreur yt-dlp : {ex.Message}");
        }
    }

    public void DeletePartialFile(DownloadItem item)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(item.DestinationPath));
        if (directory is null || !Directory.Exists(directory)) return;
        var prefix = Path.GetFileName(item.DestinationPath) + ".";
        foreach (var path in Directory.EnumerateFiles(directory, prefix + "*.part*"))
        {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static async Task ReadOutputAsync(
        Process process,
        DownloadItem item,
        Action<string> setOutputPath,
        CancellationToken token)
    {
        while (await process.StandardOutput.ReadLineAsync(token).ConfigureAwait(false) is { } line)
        {
            var fields = line.Split('|');
            if (fields.Length >= 4 && fields[0].Trim().EndsWith('%'))
            {
                var percentText = fields[0].Trim();
                var prefixEnd = percentText.LastIndexOf(']');
                if (prefixEnd >= 0) percentText = percentText[(prefixEnd + 1)..].Trim();
                var parsedPercent = double.TryParse(percentText.TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var percent);
                if (parsedPercent) item.TotalBytes = ParseLong(fields[1]);
                var downloaded = ParseLong(fields[2]);
                if (downloaded is long bytes) item.DownloadedBytes = bytes;
                if (parsedPercent && percent >= 0 && item.TotalBytes is long total && total > 0)
                    item.DownloadedBytes = Math.Min(total, Math.Max(item.DownloadedBytes, (long)(total * percent / 100)));
                if (double.TryParse(fields[3].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var speed))
                    item.BytesPerSecond = Math.Max(0, speed);
                continue;
            }

            var candidate = line.Trim();
            if (Path.IsPathFullyQualified(candidate) && Path.HasExtension(candidate))
                setOutputPath(candidate);
        }
    }

    private static long? ParseLong(string value) =>
        long.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var bytes) && bytes > 0
            ? bytes
            : null;

    private static string LastUsefulLine(string output) => output
        .Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries)
        .Select(line => line.Trim())
        .LastOrDefault(line => line.Length > 0) ?? string.Empty;

    private static string? ResolveExecutable(string? requestedPath, string exeName, string commandName)
    {
        if (!string.IsNullOrWhiteSpace(requestedPath) && File.Exists(requestedPath))
            return Path.GetFullPath(requestedPath);

        var basePaths = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, exeName),
            Path.Combine(AppContext.BaseDirectory, "tools", exeName),
        };
        var downloadsFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Downloads");
        basePaths.Add(Path.Combine(downloadsFolder, exeName));
        basePaths.Add(Path.Combine(downloadsFolder, "tools", exeName));

        var found = basePaths.FirstOrDefault(File.Exists);
        if (found is not null) return found;

        var pathExtensions = (Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE;.CMD;.BAT")
            .Split(';', StringSplitOptions.RemoveEmptyEntries);
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
                     .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(folder.Trim('"'), exeName);
            if (File.Exists(candidate)) return candidate;
            foreach (var extension in pathExtensions)
            {
                candidate = Path.Combine(folder.Trim('"'), commandName + extension);
                if (File.Exists(candidate)) return candidate;
            }
        }

        if (exeName.Equals("deno.exe", StringComparison.OrdinalIgnoreCase))
        {
            var profileDeno = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var candidate = Path.Combine(profileDeno, ".deno", "bin", exeName);
            if (File.Exists(candidate)) return candidate;
        }

        return null;
    }

    private static void Fail(DownloadItem item, string message)
    {
        item.BytesPerSecond = 0;
        item.ErrorMessage = message;
        item.Status = DownloadStatus.Failed;
    }
}
