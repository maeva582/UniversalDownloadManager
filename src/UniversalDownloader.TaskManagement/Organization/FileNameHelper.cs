namespace UniversalDownloader.TaskManagement.Organization;

/// <summary>Déduit un nom de fichier propre à partir d'une URL et évite les doublons.</summary>
public static class FileNameHelper
{
    public const string DefaultName = "telechargement";

    /// <summary>
    /// Nom tiré du dernier segment de l'URL, décodé et nettoyé.
    /// Le moteur (membre 1) peut ensuite le remplacer par celui du header Content-Disposition.
    /// </summary>
    public static string FromUrl(Uri uri)
    {
        var last = uri.Segments.Length > 0 ? uri.Segments[^1] : string.Empty;
        var name = Uri.UnescapeDataString(last).Trim('/', ' ');
        name = Sanitize(name);
        return string.IsNullOrWhiteSpace(name) ? DefaultName : name;
    }

    /// <summary>Remplace les caractères interdits par Windows (\ / : * ? " &lt; &gt; |).</summary>
    public static string Sanitize(string name)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['\\', '/', ':', '*', '?', '"', '<', '>', '|']).ToHashSet();
        var chars = name.Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray();
        var cleaned = new string(chars).Trim().TrimEnd('.');
        return cleaned.Length > 150 ? cleaned[..150] : cleaned;
    }

    /// <summary>
    /// Renvoie un chemin libre : "fichier.zip", sinon "fichier (1).zip", "fichier (2).zip"…
    /// isTaken permet aussi d'exclure les chemins réservés par d'autres tâches pas encore écrites sur disque.
    /// </summary>
    public static string MakeUnique(string folder, string fileName, Func<string, bool> isTaken)
    {
        var baseName = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        var candidate = Path.Combine(folder, fileName);
        for (var i = 1; File.Exists(candidate) || isTaken(candidate); i++)
            candidate = Path.Combine(folder, $"{baseName} ({i}){ext}");
        return candidate;
    }
}
