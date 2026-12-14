using TextFlow.Contracts.Insertion;

namespace TextFlow.Core.Operations;

/// <summary>
/// One insertion at a time, whoever asks (V0.2 H2.3): expansions and dictation share the clipboard, the keyboard and the
/// target checks. The target is validated inside the turn, so a check never goes stale while another insertion pastes.
/// </summary>
public sealed class SerialInsertionService(ITextInsertionService inner) : ITextInsertionService, IDisposable
{
    private readonly ITextInsertionService _inner = inner ?? throw new ArgumentNullException(nameof(inner));
    private readonly SemaphoreSlim _turn = new(1, 1);

    public async Task<InsertionResult> InsertAsync(InsertionRequest request, CancellationToken ct)
    {
        try
        {
            await _turn.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return new InsertionResult(InsertionStatus.Cancelled, null, TimeSpan.Zero, "Cancelled while waiting for another insertion.");
        }

        try
        {
            return await _inner.InsertAsync(request, ct).ConfigureAwait(false);
        }
        finally
        {
            try
            {
                _turn.Release();
            }
            catch (ObjectDisposedException)
            {
                // Shut down while this insertion ran.
            }
        }
    }

    public void Dispose() => _turn.Dispose();
}
