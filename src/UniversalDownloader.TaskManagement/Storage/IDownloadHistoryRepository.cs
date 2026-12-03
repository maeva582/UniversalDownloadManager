namespace UniversalDownloader.TaskManagement.Storage;

/// <summary>
/// Stockage de l'historique. Implémentation actuelle : JSON.
/// Une version SQLite pourra implémenter la même interface sans toucher au DownloadManager.
/// </summary>
public interface IDownloadHistoryRepository
{
    Task<IReadOnlyList<DownloadRecord>> LoadAsync(CancellationToken token = default);
    Task SaveAsync(IReadOnlyList<DownloadRecord> records, CancellationToken token = default);
}
