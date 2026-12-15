using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using TextFlow.App.Dictation;
using TextFlow.Core.Dictation;
using Windows.System;

namespace TextFlow.App.Pages;

/// <summary>Configuración › Dictado (V0.2 H4.4, activation): on/off, the one-time download with progress, the state.</summary>
public sealed partial class SettingsPage
{
    private bool _voiceSyncing;

    private void LoadVoice()
    {
        ShowVoiceWords();
        var setup = App.Current.DictationSetup;
        if (setup is null)
        {
            VoiceSwitch.IsEnabled = false;
            return;
        }

        ShowVoice(setup.Status);
        Loaded += OnVoiceLoaded;
        Unloaded += OnVoiceUnloaded;
    }

    private void ShowVoiceWords() => VoiceWords.Text = DictationVocabulary.Format(App.Current.DictationWords);

    private void OnVoiceWordsLostFocus(object sender, RoutedEventArgs e) => SaveVoiceWords();

    private void OnVoiceWordsKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            SaveVoiceWords();
        }
    }

    /// <summary>Saved when the box is left or on Enter, then shown as it was understood (repeats gone).</summary>
    private void SaveVoiceWords()
    {
        var words = DictationVocabulary.Parse(VoiceWords.Text);
        if (!words.SequenceEqual(App.Current.DictationWords, StringComparer.Ordinal))
        {
            App.Current.SetDictationWords(words);
            VoiceWordsStatus.Text = "Guardado. Se usa desde el próximo dictado.";
        }

        ShowVoiceWords();
    }

    private void OnResetVoiceWords(object sender, RoutedEventArgs e)
    {
        App.Current.SetDictationWords(null);
        ShowVoiceWords();
        VoiceWordsStatus.Text = "Palabras restablecidas.";
    }

    private void OnVoiceLoaded(object sender, RoutedEventArgs e)
    {
        if (App.Current.DictationSetup is { } setup)
        {
            setup.Changed -= OnVoiceChanged; // never twice
            setup.Changed += OnVoiceChanged;
            ShowVoice(setup.Status);
        }
    }

    private void OnVoiceUnloaded(object sender, RoutedEventArgs e)
    {
        if (App.Current.DictationSetup is { } setup)
        {
            setup.Changed -= OnVoiceChanged;
        }
    }

    private void OnVoiceChanged(DictationSetupStatus status) => ShowVoice(status);

    private async void OnVoiceToggled(object sender, RoutedEventArgs e)
    {
        if (_loading || _voiceSyncing || App.Current.DictationSetup is not { } setup)
        {
            return;
        }

        try
        {
            if (VoiceSwitch.IsOn)
            {
                await setup.EnableAsync();
            }
            else
            {
                await setup.DisableAsync();
            }
        }
        catch (Exception ex)
        {
            App.Current.RecordFault(ex); // async void: never let it escape
        }
    }

    private async void OnVoiceCancel(object sender, RoutedEventArgs e)
    {
        try
        {
            if (App.Current.DictationSetup is { } setup)
            {
                await setup.DisableAsync();
            }
        }
        catch (Exception ex)
        {
            App.Current.RecordFault(ex);
        }
    }

    private void ShowVoice(DictationSetupStatus status)
    {
        _voiceSyncing = true;
        VoiceSwitch.IsOn = status.Wanted;
        _voiceSyncing = false;

        var key = App.Current.DictationKeyName == "RCtrl" ? "Ctrl derecho" : App.Current.DictationKeyName;
        VoiceDescription.Text = $"Mantén {key} y habla; al soltar, se escribe donde estabas";

        var downloading = status.State == DictationSetupState.Downloading;
        VoiceProgressPanel.Visibility = downloading ? Visibility.Visible : Visibility.Collapsed;
        if (downloading)
        {
            VoiceProgress.IsIndeterminate = status.Total <= 0 || status.Unpacking;
            VoiceProgress.Value = status.Total > 0 ? (double)status.Done / status.Total : 0;
            VoiceProgressText.Text = status.Unpacking
                ? "Preparando el motor para tu GPU…"
                : status.Total > 0
                    ? string.Create(CultureInfo.CurrentCulture, $"Descargando… {status.Done / 1_000_000:N0} de {status.Total / 1_000_000:N0} MB")
                    : "Empezando la descarga…";
        }

        var text = status.State switch
        {
            DictationSetupState.Off when App.Current.DictationSetup?.Installed == false => string.Create(
                CultureInfo.CurrentCulture,
                $"Al activarlo se descarga una sola vez el modelo de voz y el motor para tu GPU (unos {DictationSetup.DownloadMegabytes:N0} MB)."),
            DictationSetupState.NeedsNvidia =>
                "El dictado necesita una tarjeta NVIDIA con un driver actualizado (CUDA 12). Este equipo no la tiene o el driver es antiguo.",
            DictationSetupState.Starting => "Iniciando…",
            DictationSetupState.Ready => $"Listo. Mantén {key} mientras hablas; un sonido y el orbe te dicen que ya escucha.",
            DictationSetupState.Failed => status.Error,
            _ => null,
        };
        VoiceStatus.Text = text ?? string.Empty;
        VoiceStatus.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }
}
