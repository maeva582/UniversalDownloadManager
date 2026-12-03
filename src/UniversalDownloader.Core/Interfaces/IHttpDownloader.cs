using UniversalDownloader.Core.Models;

namespace UniversalDownloader.Core.Interfaces;

/// <summary>
/// Contrat du moteur de téléchargement HTTP.
/// L'annulation conserve le fichier partiel pour permettre
/// une éventuelle reprise.
/// </summary>
public interface IHttpDownloader
{
    Task StartAsync(
        DownloadItem item,
        CancellationToken token);

    void DeletePartialFile(DownloadItem item);
}