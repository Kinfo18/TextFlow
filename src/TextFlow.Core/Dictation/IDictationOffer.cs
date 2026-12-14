using TextFlow.Contracts.Targeting;

namespace TextFlow.Core.Dictation;

/// <summary>
/// Hands a dictation that could not be inserted to the user (V0.2 H2.3, spec §8): on the clipboard, with a message near
/// the pointer. Called from any thread.
/// </summary>
public interface IDictationOffer
{
    /// <param name="text">User content: never log it.</param>
    /// <param name="target">The field captured when the key went down (its monitor places the message).</param>
    void Offer(string text, ActiveTarget target);
}
