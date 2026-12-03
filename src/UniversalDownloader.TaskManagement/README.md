# UniversalDownloader.TaskManagement — Membre 3

Gestion des tâches de téléchargement : file d'attente, téléchargements simultanés,
états, classement des fichiers et historique local.

## Contenu

| Fichier | Rôle |
|---|---|
| `DownloadManager.cs` | Implémente `IDownloadManager`. Ajoute, démarre, met en pause, reprend, annule les tâches et limite le nombre de téléchargements simultanés. |
| `DownloadManagerOptions.cs` | Réglages : limite de simultanés (défaut 3), dossier par défaut, classement par catégorie, suppression du partiel à l'annulation. |
| `Queue/DownloadQueue.cs` | File d'attente FIFO thread-safe, avec retrait d'une tâche précise. |
| `Organization/FileCategoryClassifier.cs` | Range les fichiers par extension : Vidéos, Musique, Images, Documents, Archives, Programmes, Pages web, Autres. |
| `Organization/FileNameHelper.cs` | Nom de fichier à partir de l'URL, nettoyage des caractères interdits, noms uniques `fichier (1).zip`. |
| `Storage/IDownloadHistoryRepository.cs` | Interface de stockage de l'historique. |
| `Storage/JsonDownloadHistoryRepository.cs` | Historique en JSON dans `%LocalAppData%\UniversalDownloader\history.json`, écriture sûre (fichier temporaire puis remplacement). |
| `Storage/DownloadRecord.cs` | Ligne d'historique sauvegardée. |

Aucun paquet NuGet n'est nécessaire. SQLite pourra être ajouté plus tard en écrivant
une classe `SqliteDownloadHistoryRepository : IDownloadHistoryRepository`, sans modifier le reste.

## États (contrat §5.2)

```
Queued ──► Downloading ──► Completed
  │  ▲         │  │
  ▼  │         │  └──► Failed ──(ResumeAsync = réessayer)──► Queued
Paused ◄───────┘
Queued / Paused / Downloading / Failed ──CancelAsync──► Cancelled
```

Correspondance avec le cahier des charges : en attente = `Queued`, en cours = `Downloading`,
terminé = `Completed`, interrompu = `Paused` (ou `Cancelled` si l'utilisateur annule), échoué = `Failed`.

Au redémarrage, une tâche qui était en cours ou en attente revient en `Paused`.

## Ce que le module attend du moteur (membre 1)

`IHttpDownloader.StartAsync(item, token)` doit :

1. **Lever une exception** en cas d'erreur (`HttpRequestException`, `IOException`…), et non l'avaler.
   Le gestionnaire la transforme en message clair (« Fichier introuvable sur le serveur (erreur 404). »).
2. **Respecter le `CancellationToken`** et laisser remonter `OperationCanceledException`.
   C'est le gestionnaire qui décide si c'est une pause ou une annulation.
3. **Ne pas modifier `Status`** : seul le gestionnaire le fait. Le moteur met à jour
   `DownloadedBytes`, `TotalBytes`, `BytesPerSecond`, `ProgressPercentage`.
4. **Pour la reprise** : si `item.DestinationPath` existe déjà, envoyer `Range: bytes=<taille>-`
   et écrire en ajout si le serveur répond 206 ; sinon recommencer depuis zéro.
5. `DestinationPath` est le **chemin complet du fichier** (dossier + nom). Le dossier existe déjà.
6. `DeletePartialFile(item)` est appelé par le gestionnaire quand une tâche est annulée
   (si `DeletePartialFileOnCancel` est vrai). Une pause ne supprime jamais le fichier partiel.

## Ce que l'interface (membre 2) doit faire

```csharp
// App.xaml.cs ou ViewModel principal
var manager = new DownloadManager(
    new HttpDownloader(),                       // moteur du membre 1
    new JsonDownloadHistoryRepository(),
    new DownloadManagerOptions { MaxConcurrentDownloads = 3 });

await manager.LoadHistoryAsync();               // au démarrage

// L'événement arrive sur un thread d'arrière-plan : repasser sur le thread UI
manager.DownloadChanged += (_, item) =>
    Application.Current.Dispatcher.Invoke(() => /* rafraîchir la ligne de item.Id */);

// Bouton Télécharger
try
{
    await manager.AddDownloadAsync(UrlTextBox.Text, dossierChoisiOuNull);
}
catch (ArgumentException ex)        // URL vide ou invalide
{
    MessageBox.Show(ex.Message);
}
catch (InvalidOperationException ex) // dossier impossible à créer
{
    MessageBox.Show(ex.Message);
}

// Boutons de chaque ligne
await manager.PauseAsync(item.Id);
await manager.ResumeAsync(item.Id);   // reprise, ou nouvelle tentative si Failed
await manager.CancelAsync(item.Id);

// Fermeture de la fenêtre
await manager.ShutdownAsync();
```

Méthodes en plus du contrat : `SetMaxConcurrentDownloads(int)`, `GetByStatus(status)`,
`RemoveAsync(id)`, `ClearFinishedAsync()`, `ActiveCount`, `QueuedCount`, événement `DownloadRemoved`.

`DownloadChanged` n'est déclenché qu'aux changements d'état. Pour la barre de progression en
temps réel, l'interface s'appuie sur `DownloadItem` (INotifyPropertyChanged côté membre 1)
ou sur un minuteur qui relit `DownloadedBytes` toutes les 500 ms.

## Vérification effectuée

Testé avec .NET 10 (SDK 10.0.115), un moteur HttpClient minimal et un serveur HTTP local :
URL invalide refusée (T02), 4 téléchargements avec limite à 2 (T01/T04), erreur 404 → `Failed`
avec message (T03), pause puis reprise par Range, annulation avec suppression du partiel (T05),
pause d'une tâche encore en file, fermeture puis relance avec historique conservé (T06),
historique corrompu sans plantage. 21 vérifications sur 21 réussies.

## Limites connues

- La reprise réelle dépend du moteur et du serveur (`Accept-Ranges` / réponse 206).
- Le nom du fichier est tiré de l'URL ; le moteur peut le corriger avec `Content-Disposition`.
- Historique en JSON ; SQLite non implémenté (prévu « si le temps le permet »).
