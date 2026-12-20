using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using TextFlow.App.Dictation;
using TextFlow.Core.Dictation;
using TextFlow.Core.Voice;
using Windows.System;

namespace TextFlow.App.Plugins;

/// <summary>Complementos › Dictado por voz (V0.2 H4.4; in Configuración until 2026-12-20): on/off, the one-time download with progress, the state.</summary>
internal sealed partial class DictationSettingsView : UserControl
{
    private bool _voiceSyncing;

    public DictationSettingsView()
    {
        InitializeComponent();
        LoadVoice();
    }

    private void LoadVoice()
    {
        ShowVoiceWords();
        ShowVoiceKeys();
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
        if (_voiceSyncing || App.Current.DictationSetup is not { } setup)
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

        var key = App.Current.DictationKeyName;
        VoiceDescription.Text = DictationStatusText.Description(key);

        var downloading = status.State == DictationSetupState.Downloading;
        VoiceProgressPanel.Visibility = downloading ? Visibility.Visible : Visibility.Collapsed;
        if (downloading)
        {
            VoiceProgress.IsIndeterminate = status.Total <= 0 || status.Unpacking;
            VoiceProgress.Value = status.Total > 0 ? (double)status.Done / status.Total : 0;
            VoiceProgressText.Text = DictationStatusText.Progress(status);
        }

        var setup = App.Current.DictationSetup;
        var text = DictationStatusText.Message(status, setup, key);
        VoiceStatus.Text = text ?? string.Empty;
        VoiceStatus.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        ShowVoiceEngine(setup);
        ShowMicrophones(status);
    }

    /// <summary>V0.2 H4.2: only with NVIDIA; without it the CPU is the engine anyway.</summary>
    private void ShowVoiceEngine(DictationSetup? setup)
    {
        VoiceEnginePanel.Visibility = setup is { NoNvidia: false } ? Visibility.Visible : Visibility.Collapsed;
        var engine = App.Current.DictationEngine;
        _voiceSyncing = true;
        VoiceEngineBox.SelectedIndex = (int)engine;
        _voiceSyncing = false;
        VoiceEngineDescription.Text = engine switch
        {
            DictationEngine.GpuWithCpuFallback => string.Create(
                CultureInfo.CurrentCulture,
                $"Si la tarjeta está ocupada (un juego) o falla, dicta con el procesador, más lento y algo menos preciso. Descarga unos {DictationStatusText.CpuModelMegabytes:N0} MB más."),
            DictationEngine.Cpu when setup is { CpuBySmallCard: true } =>
                "El procesador, porque tu tarjeta tiene poca memoria y dictaría más lento. Puedes elegir la tarjeta si quieres probarla.",
            DictationEngine.Cpu => "Siempre con el procesador: no ocupa la tarjeta, pero es más lento y algo menos preciso.",
            _ => "La tarjeta NVIDIA: lo más rápido y preciso.",
        };
    }

    private async void OnVoiceEngineChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_voiceSyncing || VoiceEngineBox.SelectedIndex < 0)
        {
            return;
        }

        try
        {
            await App.Current.SetDictationEngineAsync((DictationEngine)VoiceEngineBox.SelectedIndex);
            ShowVoiceEngine(App.Current.DictationSetup);
        }
        catch (Exception ex)
        {
            App.Current.RecordFault(ex); // async void: never let it escape
        }
    }
}
