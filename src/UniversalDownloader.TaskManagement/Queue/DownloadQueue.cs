using UniversalDownloader.Core.Models;

namespace UniversalDownloader.TaskManagement.Queue;

/// <summary>
/// File d'attente FIFO thread-safe des téléchargements en attente (statut Queued).
/// Contrairement à ConcurrentQueue, elle permet de retirer une tâche précise
/// (pause ou annulation d'une tâche qui n'a pas encore démarré).
/// </summary>
public sealed class DownloadQueue
{
    private readonly LinkedList<DownloadItem> _items = new();
    private readonly object _lock = new();

    public int Count
    {
        get { lock (_lock) return _items.Count; }
    }

    /// <summary>Ajoute une tâche en fin de file (ignorée si elle y est déjà).</summary>
    public bool Enqueue(DownloadItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        lock (_lock)
        {
            if (FindNode(item.Id) is not null) return false;
            _items.AddLast(item);
            return true;
        }
    }

    /// <summary>Retire et renvoie la première tâche de la file.</summary>
    public bool TryDequeue(out DownloadItem? item)
    {
        lock (_lock)
        {
            if (_items.First is null)
            {
                item = null;
                return false;
            }
            item = _items.First.Value;
            _items.RemoveFirst();
            return true;
        }
    }

    /// <summary>Retire une tâche précise de la file, où qu'elle soit.</summary>
    public bool Remove(Guid id)
    {
        lock (_lock)
        {
            var node = FindNode(id);
            if (node is null) return false;
            _items.Remove(node);
            return true;
        }
    }

    public bool Contains(Guid id)
    {
        lock (_lock) return FindNode(id) is not null;
    }

    /// <summary>Copie de l'ordre actuel de la file (pour affichage ou débogage).</summary>
    public IReadOnlyList<DownloadItem> Snapshot()
    {
        lock (_lock) return _items.ToList();
    }

    private LinkedListNode<DownloadItem>? FindNode(Guid id)
    {
        for (var node = _items.First; node is not null; node = node.Next)
            if (node.Value.Id == id) return node;
        return null;
    }
}
