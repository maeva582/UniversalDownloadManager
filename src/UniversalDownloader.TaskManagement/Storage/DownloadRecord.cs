using UniversalDownloader.Core.Enums;
using UniversalDownloader.Core.Models;

namespace UniversalDownloader.TaskManagement.Storage;

/// <summary>
/// Ligne d'historique sauvegardée sur disque. On ne sérialise pas DownloadItem directement
/// pour ne pas dépendre de ses détails internes (vitesse, notifications UI…).
/// </summary>
public sealed record DownloadRecord(
    Guid Id,
    string Url,
    string FileName,
    string DestinationPath,
    long? TotalBytes,
    long DownloadedBytes,
    DownloadStatus Status,
    string? ErrorMessage,
    DateTime AddedAtUtc,
    DateTime? FinishedAtUtc)
{
    public static DownloadRecord From(DownloadItem item, DateTime addedAtUtc, DateTime? finishedAtUtc) =>
        new(item.Id, item.Url, item.FileName, item.DestinationPath, item.TotalBytes,
            item.DownloadedBytes, item.Status, item.ErrorMessage, addedAtUtc, finishedAtUtc);

    public DownloadItem ToItem() => new()
    {
        Id = Id,
        Url = Url,
        FileName = FileName,
        DestinationPath = DestinationPath,
        TotalBytes = TotalBytes,
        DownloadedBytes = DownloadedBytes,
        Status = Status,
        ErrorMessage = ErrorMessage,
    };
}
