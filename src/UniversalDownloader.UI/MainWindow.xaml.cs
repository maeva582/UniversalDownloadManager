
using System;
using System.ComponentModel;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

using UniversalDownloader.Core.Enums;
using UniversalDownloader.Core.Models;
using UniversalDownloader.DownloadEngine;
using UniversalDownloader.MediaConversion;
using UniversalDownloader.TaskManagement;
using UniversalDownloader.TaskManagement.Storage;

namespace UniversalDownloader.UI;

public partial class MainWindow : Window
{
    private readonly DownloadManager _downloadManager;
    private string _downloadFolder;

    private readonly ObservableCollection<DownloadItem> _downloads =
        new();

    private bool _shutdownStarted;
    private bool _allowClose;

    public MainWindow()
    {
        InitializeComponent();

        DownloadButton.IsEnabled = false;

        var downloader = new DownloadProviderRouter(
            new YtDlpProvider(),
            new HttpDownloader());
        var options = new DownloadManagerOptions();
        _downloadFolder = options.DefaultDownloadFolder;
        DestinationFolderText.Text = _downloadFolder;

        _downloadManager = new DownloadManager(
            downloader,
            history: new JsonDownloadHistoryRepository(),
            options: options);

        _downloadManager.DownloadChanged +=
            DownloadManager_DownloadChanged;

        _downloadManager.DownloadRemoved +=
            DownloadManager_DownloadRemoved;

        DownloadsDataGrid.ItemsSource = _downloads;

        _downloads.CollectionChanged +=
            Downloads_CollectionChanged;

        UpdateEmptyState();
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await _downloadManager.LoadHistoryAsync();
            foreach (var item in _downloadManager.GetAllDownloads())
                AddDownloadToInterface(item);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"L'historique n'a pas pu être chargé : {ex.Message}",
                "Historique indisponible",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        finally
        {
            DownloadButton.IsEnabled = true;
        }
    }

    private async void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        if (_allowClose)
            return;

        e.Cancel = true;
        if (_shutdownStarted)
            return;

        _shutdownStarted = true;
        IsEnabled = false;

        try
        {
            await _downloadManager.ShutdownAsync();
        }
        finally
        {
            _allowClose = true;
            Close();
        }
    }

    private void Downloads_CollectionChanged(
        object? sender,
        NotifyCollectionChangedEventArgs e)
    {
        UpdateEmptyState();
        UpdateDownloadActions();
    }

    private void UpdateEmptyState()
    {
        EmptyStatePanel.Visibility = _downloads.Count == 0
            ? Visibility.Visible
            : Visibility.Collapsed;

        DownloadsCountText.Text = $"{_downloads.Count} ITEMS";
    }

    private void UpdateDownloadActions()
    {
        var selectedCount = DownloadsDataGrid.SelectedItems.Count;
        SelectionSummaryText.Text = $"{selectedCount} selected";
        RemoveSelectedButton.IsEnabled = selectedCount > 0;
        ClearFinishedButton.IsEnabled = _downloads.Any(IsFinished);
    }

    private static bool IsFinished(DownloadItem item) =>
        item.Status is DownloadStatus.Completed
            or DownloadStatus.Failed
            or DownloadStatus.Cancelled;

    private void DownloadsDataGrid_SelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        UpdateDownloadActions();
    }

    private void AddDownloadToInterface(DownloadItem item)
    {
        foreach (var existing in _downloads)
        {
            if (existing.Id == item.Id)
                return;
        }

        _downloads.Add(item);
    }

    private void DownloadManager_DownloadChanged(
        object? sender,
        DownloadItem item)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            AddDownloadToInterface(item);
            UpdateDownloadActions();
        }));
    }

    private void DownloadManager_DownloadRemoved(
        object? sender,
        Guid id)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            for (int i = _downloads.Count - 1; i >= 0; i--)
            {
                if (_downloads[i].Id == id)
                {
                    _downloads.RemoveAt(i);
                    break;
                }
            }
        }));
    }

    private async void DownloadButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        string url = UrlTextBox.Text.Trim();

        if (!Uri.TryCreate(
                url,
                UriKind.Absolute,
                out Uri? address) ||
            (address.Scheme != Uri.UriSchemeHttp &&
             address.Scheme != Uri.UriSchemeHttps))
        {
            MessageBox.Show(
                "Veuillez saisir une URL HTTP ou HTTPS valide.",
                "URL invalide",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);

            UrlTextBox.Focus();
            return;
        }

        try
        {
            await _downloadManager.AddDownloadAsync(
                address.AbsoluteUri,
                _downloadFolder);

            UrlTextBox.Clear();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                ex.Message,
                "Erreur de téléchargement",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void ChooseFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Choose the download folder",
            FolderName = _downloadFolder,
            Multiselect = false,
        };

        if (dialog.ShowDialog(this) != true)
            return;

        _downloadFolder = dialog.FolderName;
        DestinationFolderText.Text = _downloadFolder;
    }

    private void AddUrlButton_Click(object sender, RoutedEventArgs e)
    {
        UrlTextBox.Focus();
        UrlTextBox.SelectAll();
    }

    private void ConvertMediaButton_Click(object sender, RoutedEventArgs e)
    {
        var window = new MediaConverterWindow { Owner = this };
        window.ShowDialog();
    }

    private async void DownloadActionButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (sender is not Button button ||
            button.Tag is not DownloadItem item)
            return;

        try
        {
            if (item.Status == DownloadStatus.Failed && item.IsWebPageError)
            {
                MessageBox.Show(
                    item.ErrorMessage,
                    "This link is a web page",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            if (item.Status is DownloadStatus.Paused or DownloadStatus.Failed)
            {
                await _downloadManager.ResumeAsync(item.Id);
            }
            else if (item.Status == DownloadStatus.Downloading ||
                     item.Status == DownloadStatus.Queued)
            {
                await _downloadManager.PauseAsync(item.Id);
            }
            else if (item.Status == DownloadStatus.Completed)
            {
                if (!System.IO.File.Exists(item.DestinationPath))
                {
                    MessageBox.Show(
                        "Le fichier téléchargé est introuvable.",
                        "Ouverture impossible",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }

                Process.Start(new ProcessStartInfo(item.DestinationPath)
                {
                    UseShellExecute = true,
                });
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                ex.Message,
                "Gestion du téléchargement",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private async void CancelDownloadButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (sender is not Button button ||
            button.Tag is not DownloadItem item)
            return;

        try
        {
            await _downloadManager.CancelAsync(item.Id);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                ex.Message,
                "Annulation impossible",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private async void RemoveSelectedButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        var selected = DownloadsDataGrid.SelectedItems
            .Cast<DownloadItem>()
            .ToArray();
        if (selected.Length == 0)
            return;

        var answer = MessageBox.Show(
            $"Remove {selected.Length} selected item(s) from the dashboard? Downloaded files will stay on disk.",
            "Remove selected downloads",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question,
            MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes)
            return;

        int removed = 0;
        int active = 0;
        foreach (var item in selected)
        {
            try
            {
                if (item.Status == DownloadStatus.Downloading)
                {
                    active++;
                    continue;
                }

                if (await _downloadManager.RemoveAsync(item.Id))
                    removed++;
            }
            catch (InvalidOperationException)
            {
                active++;
            }
        }

        if (active > 0)
        {
            MessageBox.Show(
                $"Removed {removed} item(s). {active} active download(s) were kept; cancel or pause them before removing.",
                "Some items were kept",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }

    private async void ClearFinishedButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        var answer = MessageBox.Show(
            "Remove all completed, failed, and cancelled entries from the dashboard? Downloaded files will stay on disk.",
            "Clear finished downloads",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question,
            MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes)
            return;

        await _downloadManager.ClearFinishedAsync();
    }
}
