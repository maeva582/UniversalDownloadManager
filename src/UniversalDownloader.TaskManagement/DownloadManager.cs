using System.Diagnostics;
using System.Net;
using UniversalDownloader.Core.Enums;
using UniversalDownloader.Core.Interfaces;
using UniversalDownloader.Core.Models;
using UniversalDownloader.TaskManagement.Organization;
using UniversalDownloader.TaskManagement.Queue;
using UniversalDownloader.TaskManagement.Storage;

namespace UniversalDownloader.TaskManagement;

/// <summary>
/// Gère toutes les tâches : file d'attente, limite de téléchargements simultanés,
/// pause / reprise / annulation, classement des fichiers et historique.
///
/// Cycle de vie d'une tâche :
///   Queued ──► Downloading ──► Completed
///     │  ▲         │  │
///     ▼  │         │  └──► Failed ──(Resume = réessayer)──► Queued
///   Paused ◄───────┘
///   (Queued / Paused / Downloading / Failed) ──Cancel──► Cancelled
///
/// Le moteur (IHttpDownloader, membre 1) met à jour les octets et la vitesse ;
/// le DownloadManager est seul responsable du champ Status.
/// </summary>
public sealed class DownloadManager : IDownloadManager, IAsyncDisposable
{
    private readonly IHttpDownloader _downloader;
    private readonly IDownloadHistoryRepository? _history;
    private readonly DownloadManagerOptions _options;

    private readonly object _gate = new();
    private readonly List<DownloadItem> _all = new();
    private readonly Dictionary<Guid, DateTime> _addedAtUtc = new();
    private readonly Dictionary<Guid, DateTime> _finishedAtUtc = new();
    private readonly DownloadQueue _queue = new();
    private readonly Dictionary<Guid, RunningDownload> _running = new();
    private readonly SemaphoreSlim _saveLock = new(1, 1);
    private int _maxConcurrent;
    private bool _shuttingDown;

    /// <summary>
    /// Déclenché à chaque changement d'état d'une tâche (ajout, démarrage, pause, fin…).
    /// ATTENTION : peut être déclenché depuis un thread d'arrière-plan.
    /// Côté WPF, passer par Application.Current.Dispatcher.Invoke(...).
    /// </summary>
    public event EventHandler<DownloadItem>? DownloadChanged;

    /// <summary>Déclenché quand une tâche est retirée de la liste.</summary>
    public event EventHandler<Guid>? DownloadRemoved;

    public DownloadManager(
        IHttpDownloader downloader,
        IDownloadHistoryRepository? history = null,
        DownloadManagerOptions? options = null)
    {
        _downloader = downloader ?? throw new ArgumentNullException(nameof(downloader));
        _history = history;
        _options = options ?? new DownloadManagerOptions();
        _maxConcurrent = Math.Clamp(_options.MaxConcurrentDownloads, 1, 10);
    }

    public int MaxConcurrentDownloads
    {
        get { lock (_gate) return _maxConcurrent; }
    }

    public int ActiveCount
    {
        get { lock (_gate) return _running.Count; }
    }

    public int QueuedCount => _queue.Count;

    // ------------------------------------------------------------------ Historique

    /// <summary>
    /// À appeler une fois au démarrage de l'application, avant d'ajouter des tâches.
    /// Les tâches qui étaient en cours ou en attente à la fermeture reviennent en Paused.
    /// </summary>
    public async Task LoadHistoryAsync(CancellationToken token = default)
    {
        if (_history is null) return;
        var records = await _history.LoadAsync(token).ConfigureAwait(false);
        var loaded = new List<DownloadItem>();

        lock (_gate)
        {
            foreach (var record in records)
            {
                if (_all.Any(i => i.Id == record.Id)) continue;
                var item = record.ToItem();
                if (item.Status is DownloadStatus.Downloading or DownloadStatus.Queued)
                    item.Status = DownloadStatus.Paused; // interrompu par la fermeture
                _all.Add(item);
                _addedAtUtc[item.Id] = record.AddedAtUtc;
                if (record.FinishedAtUtc is { } finished) _finishedAtUtc[item.Id] = finished;
                loaded.Add(item);
            }
        }

        foreach (var item in loaded) Raise(item);
    }

    // ------------------------------------------------------------------ IDownloadManager

    /// <summary>
    /// Crée une tâche et la place dans la file. Lève ArgumentException si l'URL est invalide.
    /// destination = dossier choisi par l'utilisateur (null = dossier par défaut).
    /// </summary>
    public async Task<DownloadItem> AddDownloadAsync(string url, string? destination)
    {
        var uri = ValidateUrl(url);
        var fileName = FileNameHelper.FromUrl(uri);

        var baseFolder = string.IsNullOrWhiteSpace(destination) ? _options.DefaultDownloadFolder : destination;
        var folder = _options.OrganizeByCategory
            ? FileCategoryClassifier.GetCategoryFolder(baseFolder, fileName)
            : baseFolder;

        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"Impossible de créer le dossier « {folder} » : {ex.Message}", ex);
        }

        DownloadItem item;
        lock (_gate)
        {
            ThrowIfShuttingDown();
            var fullPath = FileNameHelper.MakeUnique(folder, fileName,
                p => _all.Any(i => string.Equals(i.DestinationPath, p, StringComparison.OrdinalIgnoreCase)
                                   && i.Status != DownloadStatus.Cancelled));
            item = new DownloadItem
            {
                Id = Guid.NewGuid(),
                Url = uri.AbsoluteUri,
                FileName = Path.GetFileName(fullPath),
                DestinationPath = fullPath,
                Status = DownloadStatus.Queued,
            };
            _all.Add(item);
            _addedAtUtc[item.Id] = DateTime.UtcNow;
            _queue.Enqueue(item);
        }

        Raise(item);
        await SaveHistoryAsync().ConfigureAwait(false);
        Pump();
        return item;
    }

    /// <summary>Met en pause une tâche en attente ou en cours. Sans effet dans les autres états.</summary>
    public async Task PauseAsync(Guid id)
    {
        RunningDownload? toStop = null;
        DownloadItem? changed = null;

        lock (_gate)
        {
            var item = Find(id);
            switch (item.Status)
            {
                case DownloadStatus.Queued:
                    _queue.Remove(id);
                    item.Status = DownloadStatus.Paused;
                    changed = item;
                    break;
                case DownloadStatus.Downloading when _running.TryGetValue(id, out var run):
                    run.StopAs = DownloadStatus.Paused;
                    toStop = run;
                    break;
            }
        }

        if (changed is not null)
        {
            Raise(changed);
            await SaveHistoryAsync().ConfigureAwait(false);
        }
        if (toStop is not null) await StopAndWaitAsync(toStop).ConfigureAwait(false);
    }

    /// <summary>
    /// Reprend une tâche en pause, ou relance une tâche échouée.
    /// La tâche repasse en file d'attente ; le moteur reprendra au bon octet si le serveur accepte Range.
    /// </summary>
    public async Task ResumeAsync(Guid id)
    {
        DownloadItem? changed = null;
        lock (_gate)
        {
            ThrowIfShuttingDown();
            var item = Find(id);
            if (item.Status is DownloadStatus.Paused or DownloadStatus.Failed)
            {
                item.Status = DownloadStatus.Queued;
                item.ErrorMessage = null;
                item.BytesPerSecond = 0;
                _queue.Enqueue(item);
                changed = item;
            }
        }

        if (changed is null) return;
        Raise(changed);
        await SaveHistoryAsync().ConfigureAwait(false);
        Pump();
    }

    /// <summary>Annule définitivement une tâche (et supprime le fichier partiel si l'option est active).</summary>
    public async Task CancelAsync(Guid id)
    {
        RunningDownload? toStop = null;
        DownloadItem? changed = null;

        lock (_gate)
        {
            var item = Find(id);
            switch (item.Status)
            {
                case DownloadStatus.Queued:
                case DownloadStatus.Paused:
                case DownloadStatus.Failed:
                    _queue.Remove(id);
                    item.Status = DownloadStatus.Cancelled;
                    item.BytesPerSecond = 0;
                    _finishedAtUtc[id] = DateTime.UtcNow;
                    changed = item;
                    break;
                case DownloadStatus.Downloading when _running.TryGetValue(id, out var run):
                    run.StopAs = DownloadStatus.Cancelled;
                    toStop = run;
                    break;
            }
        }

        if (changed is not null)
        {
            DeletePartialFileIfNeeded(changed);
            Raise(changed);
            await SaveHistoryAsync().ConfigureAwait(false);
        }
        if (toStop is not null) await StopAndWaitAsync(toStop).ConfigureAwait(false);
    }

    /// <summary>Copie de toutes les tâches, dans l'ordre d'ajout.</summary>
    public IReadOnlyList<DownloadItem> GetAllDownloads()
    {
        lock (_gate) return _all.ToList();
    }

    // ------------------------------------------------------------------ Fonctions en plus du contrat

    /// <summary>Change la limite de téléchargements simultanés (1 à 10) à chaud.</summary>
    public void SetMaxConcurrentDownloads(int value)
    {
        lock (_gate) _maxConcurrent = Math.Clamp(value, 1, 10);
        Pump();
    }

    public IReadOnlyList<DownloadItem> GetByStatus(DownloadStatus status)
    {
        lock (_gate) return _all.Where(i => i.Status == status).ToList();
    }

    /// <summary>Retire une tâche de la liste et de l'historique (le fichier téléchargé est conservé).</summary>
    public async Task<bool> RemoveAsync(Guid id)
    {
        lock (_gate)
        {
            var item = _all.FirstOrDefault(i => i.Id == id);
            if (item is null) return false;
            if (item.Status == DownloadStatus.Downloading)
                throw new InvalidOperationException("Mettez en pause ou annulez la tâche avant de la retirer.");
            _queue.Remove(id);
            _all.Remove(item);
            _addedAtUtc.Remove(id);
            _finishedAtUtc.Remove(id);
        }

        DownloadRemoved?.Invoke(this, id);
        await SaveHistoryAsync().ConfigureAwait(false);
        return true;
    }

    /// <summary>Vide l'historique des tâches terminées, annulées et échouées.</summary>
    public async Task<int> ClearFinishedAsync()
    {
        List<Guid> removed;
        lock (_gate)
        {
            removed = _all
                .Where(i => i.Status is DownloadStatus.Completed or DownloadStatus.Cancelled or DownloadStatus.Failed)
                .Select(i => i.Id).ToList();
            _all.RemoveAll(i => removed.Contains(i.Id));
            foreach (var id in removed)
            {
                _addedAtUtc.Remove(id);
                _finishedAtUtc.Remove(id);
            }
        }

        foreach (var id in removed) DownloadRemoved?.Invoke(this, id);
        await SaveHistoryAsync().ConfigureAwait(false);
        return removed.Count;
    }

    /// <summary>
    /// À appeler à la fermeture de l'application : met en pause les tâches en cours
    /// (elles pourront reprendre au prochain lancement) puis sauvegarde l'historique.
    /// </summary>
    public async Task ShutdownAsync()
    {
        List<RunningDownload> toStop;
        lock (_gate)
        {
            _shuttingDown = true;
            toStop = _running.Values.ToList();
            foreach (var run in toStop) run.StopAs = DownloadStatus.Paused;
        }

        await Task.WhenAll(toStop.Select(StopAndWaitAsync)).ConfigureAwait(false);
        await SaveHistoryAsync().ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync() => await ShutdownAsync().ConfigureAwait(false);

    // ------------------------------------------------------------------ Ordonnancement

    /// <summary>Démarre des tâches de la file tant qu'il reste des places libres.</summary>
    private void Pump()
    {
        var started = new List<DownloadItem>();
        lock (_gate)
        {
            while (!_shuttingDown && _running.Count < _maxConcurrent && _queue.TryDequeue(out var item))
            {
                if (item is null || item.Status != DownloadStatus.Queued) continue;

                item.Status = DownloadStatus.Downloading;
                item.ErrorMessage = null;
                var run = new RunningDownload(new CancellationTokenSource());
                _running[item.Id] = run;
                // Task.Run : la partie synchrone du moteur ne bloque ni ce verrou ni le thread UI.
                run.Task = Task.Run(() => RunAsync(item, run));
                started.Add(item);
            }
        }

        foreach (var item in started) Raise(item);
    }

    private async Task RunAsync(DownloadItem item, RunningDownload run)
    {
        DownloadStatus finalStatus;
        string? error = null;

        try
        {
            await _downloader.StartAsync(item, run.Cts.Token).ConfigureAwait(false);

            // Si le moteur a lui-même marqué l'échec sans lever d'exception, on le respecte.
            if (item.Status == DownloadStatus.Failed)
            {
                finalStatus = DownloadStatus.Failed;
                error = item.ErrorMessage ?? "Échec du téléchargement.";
            }
            else
            {
                finalStatus = DownloadStatus.Completed;
            }
        }
        catch (OperationCanceledException) when (run.Cts.IsCancellationRequested)
        {
            // Annulation demandée par nous : pause ou annulation selon la demande.
            finalStatus = run.StopAs ?? DownloadStatus.Cancelled;
        }
        catch (Exception ex)
        {
            finalStatus = DownloadStatus.Failed;
            error = ToFriendlyMessage(ex);
        }

        lock (_gate)
        {
            _running.Remove(item.Id);
            item.Status = finalStatus;
            item.ErrorMessage = error;
            item.BytesPerSecond = 0;

            if (finalStatus == DownloadStatus.Completed)
            {
                // ProgressPercentage est calculé par DownloadItem (membre 1) : il passera à 100 %.
                if (item.TotalBytes is null) item.TotalBytes = item.DownloadedBytes;
            }
            if (finalStatus is DownloadStatus.Completed or DownloadStatus.Cancelled or DownloadStatus.Failed)
                _finishedAtUtc[item.Id] = DateTime.UtcNow;
        }
        run.Cts.Dispose();

        if (finalStatus == DownloadStatus.Cancelled) DeletePartialFileIfNeeded(item);

        Raise(item);
        await SaveHistoryAsync().ConfigureAwait(false);
        Pump();
    }

    // ------------------------------------------------------------------ Utilitaires

    private static Uri ValidateUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
            throw new ArgumentException("Veuillez saisir une URL.");

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrEmpty(uri.Host))
            throw new ArgumentException("URL invalide : elle doit commencer par http:// ou https://");

        return uri;
    }

    private static string ToFriendlyMessage(Exception ex) => ex switch
    {
        HttpRequestException { StatusCode: HttpStatusCode.NotFound } => "Fichier introuvable sur le serveur (erreur 404).",
        HttpRequestException { StatusCode: HttpStatusCode.Forbidden } => "Accès refusé par le serveur (erreur 403).",
        HttpRequestException { StatusCode: { } code } => $"Erreur du serveur : HTTP {(int)code} ({code}).",
        HttpRequestException => "Problème réseau : serveur injoignable ou connexion interrompue.",
        TaskCanceledException or TimeoutException => "Délai d'attente dépassé : le serveur ne répond pas.",
        UnauthorizedAccessException => "Accès refusé au dossier de destination.",
        IOException io => $"Erreur d'écriture du fichier : {io.Message}",
        _ => ex.Message,
    };

    private void DeletePartialFileIfNeeded(DownloadItem item)
    {
        if (!_options.DeletePartialFileOnCancel) return;
        try
        {
            // Suppression confiée au moteur (membre 1) : IHttpDownloader.DeletePartialFile.
            _downloader.DeletePartialFile(item);
            item.DownloadedBytes = 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"[DownloadManager] Fichier partiel non supprimé : {ex.Message}");
        }
    }

    private async Task SaveHistoryAsync()
    {
        if (_history is null) return;
        await _saveLock.WaitAsync().ConfigureAwait(false);
        try
        {
            // L'instantané est pris APRÈS avoir obtenu le verrou : la dernière sauvegarde est toujours la plus récente.
            List<DownloadRecord> snapshot;
            lock (_gate)
            {
                snapshot = _all.Select(i => DownloadRecord.From(
                    i,
                    _addedAtUtc.GetValueOrDefault(i.Id, DateTime.UtcNow),
                    _finishedAtUtc.TryGetValue(i.Id, out var f) ? f : null)).ToList();
            }
            await _history.SaveAsync(snapshot).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Une erreur d'historique ne doit jamais arrêter les téléchargements.
            Debug.WriteLine($"[DownloadManager] Sauvegarde de l'historique impossible : {ex.Message}");
        }
        finally
        {
            _saveLock.Release();
        }
    }

    /// <summary>Annule HORS verrou (les continuations peuvent s'exécuter sur ce thread) puis attend la fin.</summary>
    private static async Task StopAndWaitAsync(RunningDownload run)
    {
        try { run.Cts.Cancel(); }
        catch (ObjectDisposedException) { /* la tâche venait de se terminer */ }
        await run.Task.ConfigureAwait(false);
    }

    private DownloadItem Find(Guid id) =>
        _all.FirstOrDefault(i => i.Id == id)
        ?? throw new KeyNotFoundException($"Aucune tâche avec l'identifiant {id}.");

    private void ThrowIfShuttingDown()
    {
        if (_shuttingDown) throw new InvalidOperationException("Le gestionnaire est en cours de fermeture.");
    }

    private void Raise(DownloadItem item) => DownloadChanged?.Invoke(this, item);

    private sealed class RunningDownload(CancellationTokenSource cts)
    {
        public CancellationTokenSource Cts { get; } = cts;
        public Task Task { get; set; } = Task.CompletedTask;
        public DownloadStatus? StopAs { get; set; }
    }
}
