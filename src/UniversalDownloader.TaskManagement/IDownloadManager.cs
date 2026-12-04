using UniversalDownloader.Core.Models;

namespace UniversalDownloader.TaskManagement;

/// <summary>
/// Contrat du gestionnaire de téléchargements (dossier technique §5.3).
/// Placé dans TaskManagement pour ne pas modifier le projet Core du membre 1 ;
/// le chef de projet peut le déplacer dans Core/Interfaces s'il le souhaite.
/// </summary>
public interface IDownloadManager
{
    Task<DownloadItem> AddDownloadAsync(string url, string? destination);
    Task PauseAsync(Guid id);
    Task ResumeAsync(Guid id);
    Task CancelAsync(Guid id);
    IReadOnlyList<DownloadItem> GetAllDownloads();
}
