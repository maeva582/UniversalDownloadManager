
using System;
using System.Windows;

namespace UniversalDownloader.UI;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    private void DownloadButton_Click(object sender, RoutedEventArgs e)
    {
        string url = UrlTextBox.Text.Trim();

        if (string.IsNullOrWhiteSpace(url))
        {
            MessageBox.Show(
                "Veuillez saisir une URL de téléchargement.",
                "URL manquante",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);

            UrlTextBox.Focus();
            return;
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? adresse) ||
            (adresse.Scheme != Uri.UriSchemeHttp &&
             adresse.Scheme != Uri.UriSchemeHttps))
        {
            MessageBox.Show(
                "Veuillez saisir une URL HTTP ou HTTPS valide.",
                "URL invalide",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);

            UrlTextBox.Focus();
            return;
        }

        MessageBox.Show(
            "URL valide et prête à être transmise au moteur de téléchargement.\n\n"
            + adresse.AbsoluteUri,
            "URL validée",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }
}
