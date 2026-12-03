# UniversalDownloader - Architecture

## 1. Présentation

UniversalDownloader est une application desktop développée
en C# avec WPF et .NET 10.

Le projet est organisé en plusieurs modules indépendants.

## 2. UniversalDownloader.Core

Ce projet contient les éléments communs :

- DownloadItem : modèle représentant un téléchargement.
- DownloadStatus : états d'un téléchargement.
- IHttpDownloader : contrat du moteur HTTP.

Il ne dépend pas de l'interface graphique.

## 3. UniversalDownloader.DownloadEngine

Ce projet implémente le téléchargement HTTP/HTTPS.

Responsabilités :

- Vérification des URL.
- Requête HTTP.
- Écriture des fichiers.
- Suivi de la progression.
- Gestion des erreurs.
- Conservation des fichiers partiels.
- Tentative de reprise avec HTTP Range lorsque le serveur le permet.

## 4. UniversalDownloader.Tests

Contient les tests automatiques du moteur.

## 5. Communication entre les modules

L'interface et le gestionnaire de tâches utilisent
les contrats définis dans UniversalDownloader.Core.

Le moteur implémente IHttpDownloader.