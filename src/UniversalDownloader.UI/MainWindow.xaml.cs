
using System;
using System.ComponentModel;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

using UniversalDownloader.Core.Enums;
using UniversalDownloader.Core.Models;
using UniversalDownloader.DownloadEngine;
using UniversalDownloader.TaskManagement;
using UniversalDownloader.TaskManagement.Storage;

namespace UniversalDownloader.UI;

public partial class MainWindow : Window
{
    private readonly DownloadManager _downloadManager;

    private readonly ObservableCollection<DownloadItem> _downloads =
        new();

    private bool _shutdownStarted;
    private bool _allowClose;

    public MainWindow()
    {
        InitializeComponent();

        DownloadButton.IsEnabled = false;

        var downloader = new HttpDownloader();
        var options = new DownloadManagerOptions();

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
    }

    private void UpdateEmptyState()
    {
        EmptyStatePanel.Visibility = _downloads.Count == 0
            ? Visibility.Visible
            : Visibility.Collapsed;

        DownloadsCountText.Text = $"{_downloads.Count} ITEMS";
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
                null);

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

    private async void PauseResumeButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (sender is not Button button ||
            button.Tag is not DownloadItem item)
            return;

        try
        {
            if (item.Status == DownloadStatus.Paused)
            {
                await _downloadManager.ResumeAsync(item.Id);
                button.Content = "Ⅱ";
            }
            else if (item.Status == DownloadStatus.Downloading ||
                     item.Status == DownloadStatus.Queued)
            {
                await _downloadManager.PauseAsync(item.Id);
                button.Content = "▶";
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
}
