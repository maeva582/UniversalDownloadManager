
using System;
using System.Windows;

namespace PrimeDownloadManager
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
        }

        private void DownloadButton_Click(object sender, RoutedEventArgs e)
        {
            string url = UrlTextBox.Text.Trim();

            // Vérifier si le champ est vide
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

            // Vérifier le format de l'URL
            bool urlValide = Uri.TryCreate(
                url,
                UriKind.Absolute,
                out Uri adresse);

            if (!urlValide ||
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

            // URL prête pour le moteur du membre 1
            MessageBox.Show(
                "L'URL est valide et prête à être transmise au moteur de téléchargement.\n\n"
                + adresse.AbsoluteUri,
                "URL validée",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }
}
