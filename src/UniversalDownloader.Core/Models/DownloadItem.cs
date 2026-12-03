using System.ComponentModel;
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
                OnPropertyChanged(nameof(ProgressPercentage));
        }
    }

    public long DownloadedBytes
    {
        get => _downloadedBytes;
        set
        {
            if (Set(ref _downloadedBytes, value))
                OnPropertyChanged(nameof(ProgressPercentage));
        }
    }

    public double BytesPerSecond
    {
        get => _bytesPerSecond;
        set => Set(ref _bytesPerSecond, value);
    }

    public double? ProgressPercentage =>
        TotalBytes is > 0
            ? Math.Round(DownloadedBytes * 100.0 / TotalBytes.Value, 1)
            : null;

    public DownloadStatus Status
    {
        get => _status;
        set => Set(ref _status, value);
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        set => Set(ref _errorMessage, value);
    }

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