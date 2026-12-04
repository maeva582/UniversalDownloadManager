using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;
using Microsoft.Win32;
using UniversalDownloader.MediaConversion;

namespace UniversalDownloader.UI;

public partial class MediaConverterWindow : Window
{
    private readonly FfmpegAudioConverter _converter = new();
    private CancellationTokenSource? _conversionCts;
    private string? _completedOutputPath;

    public MediaConverterWindow()
    {
        InitializeComponent();
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        FfmpegPathTextBox.Text = FfmpegAudioConverter.FindExecutable() ?? string.Empty;
        UpdateFfmpegHelp();
        UpdateQualityControls();
        UpdateConvertButton();
    }

    private void BrowseSourceButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select a video or media file",
            Filter = "Media files|*.mp4;*.mkv;*.webm;*.mov;*.avi;*.wmv;*.flv;*.m4v;*.mp3;*.wav;*.m4a;*.ogg;*.flac|All files|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };

        if (dialog.ShowDialog(this) != true)
            return;

        SourcePathTextBox.Text = dialog.FileName;
        if (string.IsNullOrWhiteSpace(OutputPathTextBox.Text))
            OutputPathTextBox.Text = Path.ChangeExtension(
                $"{Path.Combine(Path.GetDirectoryName(dialog.FileName)!, Path.GetFileNameWithoutExtension(dialog.FileName))}-audio",
                FfmpegAudioConverter.GetExtension(GetSelectedFormat()));

        UpdateConvertButton();
    }

    private void BrowseOutputButton_Click(object sender, RoutedEventArgs e)
    {
        var format = GetSelectedFormat();
        var extension = FfmpegAudioConverter.GetExtension(format);
        var sourceName = string.IsNullOrWhiteSpace(SourcePathTextBox.Text)
            ? "audio"
            : Path.GetFileNameWithoutExtension(SourcePathTextBox.Text);
        var dialog = new SaveFileDialog
        {
            Title = "Choose the audio output file",
            Filter = $"{format} audio (*{extension})|*{extension}|All files|*.*",
            DefaultExt = extension,
            AddExtension = true,
            FileName = Path.ChangeExtension($"{sourceName}-audio", extension),
            OverwritePrompt = false,
        };

        if (dialog.ShowDialog(this) != true)
            return;

        OutputPathTextBox.Text = dialog.FileName;
        UpdateConvertButton();
    }

    private void BrowseFfmpegButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select ffmpeg.exe",
            Filter = "FFmpeg executable (ffmpeg.exe)|ffmpeg.exe|Executable files (*.exe)|*.exe",
            CheckFileExists = true,
            Multiselect = false,
        };

        if (dialog.ShowDialog(this) != true)
            return;

        FfmpegPathTextBox.Text = dialog.FileName;
        UpdateFfmpegHelp();
        UpdateConvertButton();
    }

    private void FormatComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (FormatComboBox is null || QualityComboBox is null || OutputPathTextBox is null)
            return;

        UpdateQualityControls();
        if (!string.IsNullOrWhiteSpace(OutputPathTextBox.Text))
            OutputPathTextBox.Text = Path.ChangeExtension(
                OutputPathTextBox.Text,
                FfmpegAudioConverter.GetExtension(GetSelectedFormat()));
    }

    private void UpdateQualityControls()
    {
        if (QualityComboBox is null || FormatComboBox is null || QualityHelpText is null)
            return;

        var hasBitrate = FfmpegAudioConverter.SupportsBitrate(GetSelectedFormat());
        QualityComboBox.IsEnabled = hasBitrate;
        QualityHelpText.Text = hasBitrate
            ? "Higher bitrates preserve more detail and create larger files."
            : "Lossless output; bitrate selection does not apply.";
    }

    private void UpdateFfmpegHelp()
    {
        if (FfmpegPathTextBox is null || FfmpegHelpText is null)
            return;

        var available = File.Exists(FfmpegPathTextBox.Text);
        FfmpegHelpText.Visibility = available ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateConvertButton()
    {
        if (ConvertButton is null || SourcePathTextBox is null || OutputPathTextBox is null || FfmpegPathTextBox is null)
            return;

        ConvertButton.IsEnabled =
            File.Exists(SourcePathTextBox.Text) &&
            !string.IsNullOrWhiteSpace(OutputPathTextBox.Text) &&
            File.Exists(FfmpegPathTextBox.Text) &&
            _conversionCts is null;
    }

    private async void ConvertButton_Click(object sender, RoutedEventArgs e)
    {
        if (!Enum.TryParse<AudioOutputFormat>(
                ((ComboBoxItem)FormatComboBox.SelectedItem).Tag?.ToString(),
                out var format))
            return;

        var bitrate = FfmpegAudioConverter.SupportsBitrate(format)
            ? int.Parse(((ComboBoxItem)QualityComboBox.SelectedItem).Tag!.ToString()!)
            : 0;

        if (string.IsNullOrWhiteSpace(OutputPathTextBox.Text))
        {
            BrowseOutputButton_Click(sender, e);
            if (string.IsNullOrWhiteSpace(OutputPathTextBox.Text)) return;
        }

        if (File.Exists(OutputPathTextBox.Text))
        {
            var overwrite = MessageBox.Show(
                $"The output file already exists:\n{OutputPathTextBox.Text}\n\nReplace it after conversion succeeds?",
                "Confirm replacement",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question,
                MessageBoxResult.No);
            if (overwrite != MessageBoxResult.Yes) return;
        }

        _conversionCts = new CancellationTokenSource();
        _completedOutputPath = null;
        OpenOutputButton.Visibility = Visibility.Collapsed;
        SetInputsEnabled(false);
        ConvertButton.Content = "CONVERTING…";
        ConvertButton.IsEnabled = false;
        CancelButton.Visibility = Visibility.Visible;
        ConversionProgressBar.Value = 0;
        ConversionProgressBar.IsIndeterminate = true;
        StatusTextBlock.Text = "Preparing the conversion…";

        var reporter = new Progress<AudioConversionProgress>(UpdateProgress);
        try
        {
            await _converter.ConvertAsync(
                FfmpegPathTextBox.Text,
                SourcePathTextBox.Text,
                OutputPathTextBox.Text,
                format,
                bitrate,
                reporter,
                _conversionCts.Token);

            _completedOutputPath = OutputPathTextBox.Text;
            ConversionProgressBar.IsIndeterminate = false;
            ConversionProgressBar.Value = 100;
            StatusTextBlock.Text = $"Conversion complete: {_completedOutputPath}";
            OpenOutputButton.Visibility = Visibility.Visible;
        }
        catch (OperationCanceledException)
        {
            StatusTextBlock.Text = "Conversion cancelled.";
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = $"Conversion failed: {ex.Message}";
            MessageBox.Show(
                ex.Message,
                "Audio conversion failed",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            _conversionCts.Dispose();
            _conversionCts = null;
            CancelButton.Visibility = Visibility.Collapsed;
            ConvertButton.Content = "CONVERT";
            SetInputsEnabled(true);
            UpdateConvertButton();
        }
    }

    private void UpdateProgress(AudioConversionProgress progress)
    {
        if (progress.Percent is double percent)
        {
            ConversionProgressBar.IsIndeterminate = false;
            ConversionProgressBar.Value = percent;
            var elapsedText = progress.Elapsed.ToString(@"hh\:mm\:ss");
            StatusTextBlock.Text = $"Converting… {percent:F0}% ({elapsedText})";
        }
        else
        {
            ConversionProgressBar.IsIndeterminate = true;
            StatusTextBlock.Text = "Converting… duration unavailable; progress is indeterminate.";
        }
    }

    private void SetInputsEnabled(bool enabled)
    {
        SourcePathTextBox.IsEnabled = enabled;
        OutputPathTextBox.IsEnabled = enabled;
        FormatComboBox.IsEnabled = enabled;
        QualityComboBox.IsEnabled = enabled &&
            FfmpegAudioConverter.SupportsBitrate(GetSelectedFormat());
        BrowseSourceButton.IsEnabled = enabled;
        BrowseOutputButton.IsEnabled = enabled;
        BrowseFfmpegButton.IsEnabled = enabled;
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        _conversionCts?.Cancel();
        StatusTextBlock.Text = "Cancelling conversion…";
    }

    private void OpenOutputButton_Click(object sender, RoutedEventArgs e)
    {
        var outputPath = _completedOutputPath;
        if (outputPath is null || !File.Exists(outputPath))
            return;

        try
        {
            Process.Start(new ProcessStartInfo(outputPath)
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Could not open audio file", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void FfmpegHelpLink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        e.Handled = true;
    }

    private void Window_Closed(object? sender, EventArgs e) => _conversionCts?.Cancel();

    private AudioOutputFormat GetSelectedFormat()
    {
        if (FormatComboBox.SelectedItem is ComboBoxItem item &&
            Enum.TryParse<AudioOutputFormat>(item.Tag?.ToString(), out var format))
            return format;

        return AudioOutputFormat.Mp3;
    }
}
