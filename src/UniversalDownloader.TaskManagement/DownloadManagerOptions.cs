namespace UniversalDownloader.TaskManagement;

public sealed class DownloadManagerOptions
{
    /// <summary>Nombre maximum de téléchargements simultanés (1 à 10).</summary>
    public int MaxConcurrentDownloads { get; set; } = 3;

    /// <summary>Dossier utilisé quand l'utilisateur n'en choisit pas.</summary>
    public string DefaultDownloadFolder { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "UniversalDownloader");

    /// <summary>Si vrai, range chaque fichier dans un sous-dossier (Vidéos, Documents…).</summary>
    public bool OrganizeByCategory { get; set; } = true;

    /// <summary>Si vrai, supprime le fichier partiel quand une tâche est annulée.</summary>
    public bool DeletePartialFileOnCancel { get; set; } = true;
}
