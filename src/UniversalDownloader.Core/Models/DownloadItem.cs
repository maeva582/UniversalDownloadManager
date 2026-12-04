using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using UniversalDownloader.Core.Enums;

namespace UniversalDownloader.Core.Models;

public class DownloadItem : INotifyPropertyChanged
{
    private string _fileName = "";
    private string _destinationPath = "";
    private long? _totalBytes;
    private long _downloadedBytes;
    private double _bytesPerSecond;
    private DownloadStatus _status = DownloadStatus.Queued;
    private string? _errorMessage;

    public Guid Id { get; init; } = Guid.NewGuid();

    public string Url { get; set; } = "";

    public string FileName
    {
        get => _fileName;
        set => Set(ref _fileName, value);
    }

    public string DestinationPath
    {
        get => _destinationPath;
        set => Set(ref _destinationPath, value);
    }

    public long? TotalBytes
    {
        get => _totalBytes;
        set
        {
            if (Set(ref _totalBytes, value))
            {
                OnPropertyChanged(nameof(ProgressPercentage));
                OnPropertyChanged(nameof(RemainingTimeText));
            }
        }
    }

    public long DownloadedBytes
    {
        get => _downloadedBytes;
        set
        {
            if (Set(ref _downloadedBytes, value))
            {
                OnPropertyChanged(nameof(ProgressPercentage));
                OnPropertyChanged(nameof(RemainingTimeText));
            }
        }
    }

    public double BytesPerSecond
    {
        get => _bytesPerSecond;
        set
        {
            if (Set(ref _bytesPerSecond, value))
            {
                OnPropertyChanged(nameof(SpeedText));
                OnPropertyChanged(nameof(RemainingTimeText));
            }
        }
    }

    public string SpeedText => FormatSpeed(BytesPerSecond);

    public string RemainingTimeText
    {
        get
        {
            if (Status == DownloadStatus.Completed) return "Done";
            if (Status == DownloadStatus.Failed || Status == DownloadStatus.Cancelled) return "—";
            if (Status == DownloadStatus.Paused) return "Paused";
            if (Status == DownloadStatus.Queued) return "Queued";
            if (TotalBytes is not long total) return "—";
            if (BytesPerSecond < 1) return "Calculating…";

            var remainingBytes = Math.Max(0, total - DownloadedBytes);
            var seconds = Math.Min(
                remainingBytes / BytesPerSecond,
                TimeSpan.MaxValue.TotalSeconds);
            var remaining = TimeSpan.FromSeconds(seconds);
            if (remaining.TotalSeconds < 1) return "< 1 sec";
            if (remaining.TotalDays >= 1)
                return $"{(int)remaining.TotalDays}d {remaining.Hours:00}h";
            if (remaining.TotalHours >= 1)
                return $"{(int)remaining.TotalHours}h {remaining.Minutes:00}m";

            return remaining.ToString(@"mm\:ss", CultureInfo.InvariantCulture);
        }
    }

    public double? ProgressPercentage =>
        TotalBytes is > 0
            ? Math.Round(DownloadedBytes * 100.0 / TotalBytes.Value, 1)
            : null;

    private static string FormatSpeed(double bytesPerSecond)
    {
        if (bytesPerSecond < 0) bytesPerSecond = 0;
        string[] units = ["B/s", "KB/s", "MB/s", "GB/s", "TB/s"];
        var size = bytesPerSecond;
        var unit = 0;
        while (size >= 1000 && unit < units.Length - 1)
        {
            size /= 1000;
            unit++;
        }

        return unit == 0
            ? $"{size.ToString("N0", CultureInfo.CurrentCulture)} {units[unit]}"
            : $"{size.ToString("N1", CultureInfo.CurrentCulture)} {units[unit]}";
    }

    public DownloadStatus Status
    {
        get => _status;
        set
        {
            if (Set(ref _status, value))
            {
                OnPropertyChanged(nameof(RemainingTimeText));
                OnPropertyChanged(nameof(ActionLabel));
            }
        }
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        set
        {
            if (Set(ref _errorMessage, value))
            {
                OnPropertyChanged(nameof(IsWebPageError));
                OnPropertyChanged(nameof(ActionLabel));
            }
        }
    }

    public bool IsWebPageError =>
        ErrorMessage?.StartsWith("Le lien fourni (", StringComparison.OrdinalIgnoreCase) == true;

    public string ActionLabel => Status switch
    {
        DownloadStatus.Queued or DownloadStatus.Downloading => "PAUSE",
        DownloadStatus.Paused => "RESUME",
        DownloadStatus.Failed when IsWebPageError => "INFO",
        DownloadStatus.Failed => "RETRY",
        DownloadStatus.Completed => "OPEN",
        _ => string.Empty,
    };

    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged(
        [CallerMemberName] string? name = null)
    {
        PropertyChanged?.Invoke(
            this,
            new PropertyChangedEventArgs(name));
    }

    private bool Set<T>(
        ref T field,
        T value,
        [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;

        field = value;
        OnPropertyChanged(name);
        return true;
    }
}
