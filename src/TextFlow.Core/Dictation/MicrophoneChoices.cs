using TextFlow.Contracts.Voice;

namespace TextFlow.Core.Dictation;

/// <summary>The microphone chosen for dictation (V0.2 H4.4), as saved in settings.json.</summary>
/// <param name="Name">Kept to name it in Configuración while it is unplugged.</param>
public sealed record DictationMicrophone(string Id, string Name);

/// <param name="Microphone">Null is Windows' default device.</param>
public sealed record MicrophoneChoice(string Label, DictationMicrophone? Microphone);

/// <summary>What the microphone list in Configuración shows, and which entry is the saved one.</summary>
public sealed record MicrophoneChoices(IReadOnlyList<MicrophoneChoice> Items, int Selected)
{
    /// <summary>Windows' default first, then the connected ones; a saved one that is unplugged stays at the end.</summary>
    public static MicrophoneChoices For(IReadOnlyList<MicrophoneInfo> connected, DictationMicrophone? saved)
    {
        ArgumentNullException.ThrowIfNull(connected);
        var defaultName = connected.FirstOrDefault(microphone => microphone.IsDefault)?.Name;
        var items = new List<MicrophoneChoice>
        {
            new(defaultName is null ? "El de Windows" : $"El de Windows ({defaultName})", null),
        };
        items.AddRange(connected.Select(
            microphone => new MicrophoneChoice(microphone.Name, new DictationMicrophone(microphone.Id, microphone.Name))));
        if (saved is null)
        {
            return new MicrophoneChoices(items, Selected: 0);
        }

        var selected = items.FindIndex(item => item.Microphone?.Id == saved.Id);
        if (selected < 0)
        {
            items.Add(new MicrophoneChoice($"{saved.Name} (no conectado)", saved));
            selected = items.Count - 1;
        }

        return new MicrophoneChoices(items, selected);
    }
}
