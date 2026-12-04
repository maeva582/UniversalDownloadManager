using System.Diagnostics;
using System.Globalization;

namespace UniversalDownloader.MediaConversion;

public sealed class FfmpegAudioConverter
{
    public static string? FindExecutable(string fileName = "ffmpeg.exe")
    {
        var localPaths = new[]
        {
            Path.Combine(AppContext.BaseDirectory, fileName),
            Path.Combine(AppContext.BaseDirectory, "ffmpeg", fileName),
        };

        foreach (var path in localPaths)
            if (File.Exists(path)) return path;

        var pathValue = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathValue)) return null;

        foreach (var directory in pathValue.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(directory.Trim(), fileName);
            if (File.Exists(candidate)) return candidate;
        }

        return null;
    }

    public static bool SupportsBitrate(AudioOutputFormat format) =>
        format is AudioOutputFormat.Mp3 or AudioOutputFormat.M4a or AudioOutputFormat.Ogg;

    public static string GetExtension(AudioOutputFormat format) => format switch
    {
        AudioOutputFormat.Mp3 => ".mp3",
        AudioOutputFormat.M4a => ".m4a",
        AudioOutputFormat.Ogg => ".ogg",
        AudioOutputFormat.Flac => ".flac",
        AudioOutputFormat.Wav => ".wav",
        _ => throw new ArgumentOutOfRangeException(nameof(format)),
    };

    public static IReadOnlyList<string> BuildArguments(
        string inputPath,
        string outputPath,
        AudioOutputFormat format,
        int bitrateKbps)
    {
        if (SupportsBitrate(format) && bitrateKbps is < 64 or > 320)
            throw new ArgumentOutOfRangeException(nameof(bitrateKbps), "Choose a bitrate from 64 to 320 kbps.");

        var args = new List<string>
        {
            "-hide_banner", "-loglevel", "error", "-nostats",
            "-progress", "pipe:1",
            "-i", inputPath,
            "-map", "0:a:0",
            "-vn", "-sn", "-dn",
            "-c:a", GetEncoder(format),
        };

        if (SupportsBitrate(format))
        {
            args.Add("-b:a");
            args.Add($"{bitrateKbps}k");
        }
        else if (format == AudioOutputFormat.Wav)
        {
            args.AddRange(["-ar", "44100"]);
        }

        args.Add("-y");
        args.Add(outputPath);
        return args;
    }

    public async Task ConvertAsync(
        string ffmpegPath,
        string inputPath,
        string outputPath,
        AudioOutputFormat format,
        int bitrateKbps,
        IProgress<AudioConversionProgress>? progress = null,
        CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(ffmpegPath) || !File.Exists(ffmpegPath))
            throw new FileNotFoundException("FFmpeg executable was not found. Select ffmpeg.exe first.", ffmpegPath);
        if (!File.Exists(inputPath))
            throw new FileNotFoundException("The source media file was not found.", inputPath);

        inputPath = Path.GetFullPath(inputPath);
        outputPath = Path.GetFullPath(outputPath);
        if (string.Equals(inputPath, outputPath, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The output file must be different from the source file.");
        if (!string.Equals(Path.GetExtension(outputPath), GetExtension(format), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"The output file must use the {GetExtension(format)} extension.");
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);

        var extension = GetExtension(format);
        var temporaryPath = Path.Combine(
            Path.GetDirectoryName(outputPath)!,
            $".{Path.GetFileNameWithoutExtension(outputPath)}.{Guid.NewGuid():N}.partial{extension}");

        try
        {
            var duration = await TryGetDurationAsync(ffmpegPath, inputPath, token).ConfigureAwait(false);
            var startInfo = new ProcessStartInfo
            {
                FileName = ffmpegPath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            foreach (var argument in BuildArguments(inputPath, temporaryPath, format, bitrateKbps))
                startInfo.ArgumentList.Add(argument);

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
                throw new InvalidOperationException("FFmpeg could not be started.");

            using var cancellationRegistration = token.Register(static state =>
            {
                try { ((Process)state!).Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }, process);

            var errorTask = process.StandardError.ReadToEndAsync(token);
            while (await process.StandardOutput.ReadLineAsync(token).ConfigureAwait(false) is { } line)
            {
                if (!line.StartsWith("out_time_us=", StringComparison.Ordinal) &&
                    !line.StartsWith("out_time_ms=", StringComparison.Ordinal))
                    continue;

                var separator = line.IndexOf('=');
                if (separator < 0 || !long.TryParse(line.AsSpan(separator + 1), out var microseconds))
                    continue;

                var elapsed = TimeSpan.FromTicks(Math.Max(0, microseconds) * 10);
                double? percent = duration is > 0
                    ? Math.Clamp(elapsed.TotalSeconds / duration.Value * 100, 0, 100)
                    : null;
                progress?.Report(new AudioConversionProgress(elapsed, percent));
            }

            await process.WaitForExitAsync(token).ConfigureAwait(false);
            var error = await errorTask.ConfigureAwait(false);
            token.ThrowIfCancellationRequested();

            if (process.ExitCode != 0)
            {
                var detail = string.IsNullOrWhiteSpace(error)
                    ? "FFmpeg failed to convert the selected file."
                    : error.Trim();
                throw new InvalidOperationException(detail);
            }

            if (!File.Exists(temporaryPath))
                throw new InvalidOperationException("FFmpeg finished without creating an output file.");

            File.Move(temporaryPath, outputPath, overwrite: true);
            progress?.Report(new AudioConversionProgress(duration is > 0
                ? TimeSpan.FromSeconds(duration.Value)
                : TimeSpan.Zero, 100));
        }
        finally
        {
            try
            {
                if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static string GetEncoder(AudioOutputFormat format) => format switch
    {
        AudioOutputFormat.Mp3 => "libmp3lame",
        AudioOutputFormat.M4a => "aac",
        AudioOutputFormat.Ogg => "libvorbis",
        AudioOutputFormat.Flac => "flac",
        AudioOutputFormat.Wav => "pcm_s16le",
        _ => throw new ArgumentOutOfRangeException(nameof(format)),
    };

    private static async Task<double?> TryGetDurationAsync(
        string ffmpegPath,
        string inputPath,
        CancellationToken token)
    {
        var ffprobePath = Path.Combine(Path.GetDirectoryName(ffmpegPath)!, "ffprobe.exe");
        if (!File.Exists(ffprobePath)) ffprobePath = FindExecutable("ffprobe.exe") ?? string.Empty;
        if (string.IsNullOrEmpty(ffprobePath)) return null;

        var startInfo = new ProcessStartInfo
        {
            FileName = ffprobePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in new[]
                 {
                     "-v", "error", "-show_entries", "format=duration",
                     "-of", "default=noprint_wrappers=1:nokey=1", inputPath,
                 })
            startInfo.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start()) return null;
            var outputTask = process.StandardOutput.ReadToEndAsync(token);
            var errorTask = process.StandardError.ReadToEndAsync(token);
            await process.WaitForExitAsync(token).ConfigureAwait(false);
            _ = await errorTask.ConfigureAwait(false);
            if (process.ExitCode != 0) return null;

            var output = await outputTask.ConfigureAwait(false);
            return double.TryParse(output.Trim(), NumberStyles.Float,
                CultureInfo.InvariantCulture, out var seconds) && seconds > 0
                ? seconds
                : null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }
}
