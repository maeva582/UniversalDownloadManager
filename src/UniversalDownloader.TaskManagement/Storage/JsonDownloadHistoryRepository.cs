using System.Text.Json;
using System.Text.Json.Serialization;

namespace UniversalDownloader.TaskManagement.Storage;

/// <summary>
/// Historique dans un fichier JSON (par défaut %LocalAppData%/UniversalDownloader/history.json).
/// L'écriture passe par un fichier temporaire puis un remplacement, pour ne jamais laisser
/// un historique à moitié écrit si l'application est fermée brutalement (test T06).
/// </summary>
public sealed class JsonDownloadHistoryRepository : IDownloadHistoryRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _filePath;
    private readonly SemaphoreSlim _ioLock = new(1, 1);

    public JsonDownloadHistoryRepository(string? filePath = null)
    {
        _filePath = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "UniversalDownloader", "history.json");
    }

    public string FilePath => _filePath;

    public async Task<IReadOnlyList<DownloadRecord>> LoadAsync(CancellationToken token = default)
    {
        await _ioLock.WaitAsync(token);
        try
        {
            if (!File.Exists(_filePath)) return [];
            await using var stream = File.OpenRead(_filePath);
            var records = await JsonSerializer.DeserializeAsync<List<DownloadRecord>>(stream, JsonOptions, token);
            return records ?? [];
        }
        catch (JsonException)
        {
            // Fichier illisible : on le met de côté au lieu de faire planter l'application.
            TryBackupCorruptedFile();
            return [];
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task SaveAsync(IReadOnlyList<DownloadRecord> records, CancellationToken token = default)
    {
        await _ioLock.WaitAsync(token);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
            var tempPath = _filePath + ".tmp";
            await using (var stream = File.Create(tempPath))
            {
                await JsonSerializer.SerializeAsync(stream, records, JsonOptions, token);
            }
            File.Move(tempPath, _filePath, overwrite: true);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private void TryBackupCorruptedFile()
    {
        try
        {
            File.Move(_filePath, _filePath + $".corrompu-{DateTime.Now:yyyyMMddHHmmss}", overwrite: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
