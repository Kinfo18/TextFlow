using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TextFlow.App.Dictation;
using TextFlow.Core.Dictation;
using TextFlow.Core.Input;

namespace TextFlow.App.Pages;

/// <summary>Configuración › Dictado (V0.2 H4.4): the key to hold and the microphone.</summary>
public sealed partial class SettingsPage
{
    private IReadOnlyList<uint> _voiceKeys = [];
    private IReadOnlyList<MicrophoneChoice> _microphones = [];
    private int _microphoneQuery;

    private void ShowVoiceKeys()
    {
        var current = App.Current.DictationKey.VirtualKey;
        _voiceKeys = DictationKeyOptions.Choices(current);
        Fill(
            VoiceKeyBox,
            _voiceKeys.Select(key => DictationStatusText.KeyLabel(DictationKeyOptions.KeyName(key))),
            _voiceKeys.ToList().IndexOf(current));
    }

    private async void OnVoiceKeyChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _voiceSyncing || VoiceKeyBox.SelectedIndex < 0)
        {
            return;
        }

        try
        {
            await App.Current.SetDictationKeyAsync(_voiceKeys[VoiceKeyBox.SelectedIndex]);
            if (App.Current.DictationSetup is { } setup)
            {
                ShowVoice(setup.Status); // its texts name the key
            }
        }
        catch (Exception ex)
        {
            App.Current.RecordFault(ex); // async void: never let it escape
        }
    }

    /// <summary>The voice worker lists them, so only while dictation is on.</summary>
    private async void ShowMicrophones(DictationSetupStatus status)
    {
        var query = ++_microphoneQuery; // a slower, older answer must not win
        if (status.State != DictationSetupState.Ready)
        {
            VoiceMicrophonePanel.Visibility = Visibility.Collapsed;
            return;
        }

        try
        {
            var connected = await App.Current.ListMicrophonesAsync();
            if (connected is null || query != _microphoneQuery)
            {
                return;
            }

            var choices = MicrophoneChoices.For(connected, App.Current.DictationMicrophone);
            _microphones = choices.Items;
            Fill(VoiceMicrophoneBox, choices.Items.Select(item => item.Label), choices.Selected);
            VoiceMicrophonePanel.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            App.Current.RecordFault(ex); // async void; the panel stays as it was
        }
    }

    private void OnVoiceMicrophoneChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && !_voiceSyncing && VoiceMicrophoneBox.SelectedIndex >= 0)
        {
            App.Current.SetDictationMicrophone(_microphones[VoiceMicrophoneBox.SelectedIndex].Microphone);
        }
    }

    private void Fill(ComboBox box, IEnumerable<string> labels, int selected)
    {
        _voiceSyncing = true;
        box.Items.Clear();
        foreach (var label in labels)
        {
            box.Items.Add(label);
        }

        box.SelectedIndex = selected;
        _voiceSyncing = false;
    }
}
