namespace UniversalDownloader.TaskManagement.Organization;

/// <summary>
/// Classe les fichiers téléchargés dans un sous-dossier selon leur extension
/// (Vidéos, Musique, Images, Documents, Archives, Programmes, Autres).
/// </summary>
public static class FileCategoryClassifier
{
    public const string Other = "Autres";

    private static readonly Dictionary<string, string> ExtensionToCategory =
        BuildMap(new Dictionary<string, string[]>
        {
            ["Vidéos"] = [".mp4", ".mkv", ".avi", ".mov", ".webm", ".flv", ".wmv", ".m4v"],
            ["Musique"] = [".mp3", ".wav", ".flac", ".aac", ".ogg", ".m4a", ".wma"],
            ["Images"] = [".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".svg", ".ico"],
            ["Documents"] = [".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".txt", ".odt", ".csv", ".epub"],
            ["Archives"] = [".zip", ".rar", ".7z", ".tar", ".gz", ".bz2", ".xz", ".iso"],
            ["Programmes"] = [".exe", ".msi", ".apk", ".deb", ".rpm", ".dmg", ".appx"],
            ["Pages web"] = [".html", ".htm", ".mhtml"],
        });

    /// <summary>Renvoie le nom de catégorie pour un nom de fichier.</summary>
    public static string GetCategory(string fileName)
    {
        var ext = Path.GetExtension(fileName ?? string.Empty);
        return ExtensionToCategory.TryGetValue(ext, out var cat) ? cat : Other;
    }

    /// <summary>Dossier final : &lt;baseFolder&gt;/&lt;catégorie&gt;.</summary>
    public static string GetCategoryFolder(string baseFolder, string fileName) =>
        Path.Combine(baseFolder, GetCategory(fileName));

    private static Dictionary<string, string> BuildMap(Dictionary<string, string[]> source)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (category, extensions) in source)
            foreach (var ext in extensions)
                map[ext] = category;
        return map;
    }
}
