namespace Rdp.Shared;

/// <summary>
/// Orchestrates the "server certificate changed" confirmation.
///
/// The native callback runs on the RDP thread and must return the decision
/// before the connection can continue, so the dialog is shown on the UI thread
/// while the RDP thread waits on a plain event. The wait is bounded and
/// interruptible: <see cref="Cancel"/> is called when the session stops, so
/// closing the app never leaves the connect thread stuck behind a dialog.
///
/// Both clients plug in their own window through <see cref="Post"/>,
/// <see cref="Show"/> and <see cref="CloseOpen"/>.
/// </summary>
public static class CertificatePrompt
{
    private static readonly object Sync = new();
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    private static volatile bool _cancelled;
    private static ManualResetEventSlim? _answered;

    /// <summary>Marshals an action to the UI thread; returns false when no UI is available.</summary>
    public static Func<Action, bool>? Post { get; set; }

    /// <summary>
    /// Shows the dialog on the UI thread and returns the decision. The task may
    /// complete later; the RDP thread keeps waiting in <see cref="Ask"/>.
    /// </summary>
    public static Func<CertificateInfo, Task<CertificateDecision>>? Show { get; set; }

    /// <summary>Closes the open dialog on the UI thread, if any.</summary>
    public static Action? CloseOpen { get; set; }

    /// <summary>Called on the RDP thread; blocks until the user decides or the wait is cancelled.</summary>
    public static CertificateDecision Ask(CertificateInfo info)
    {
        var post = Post;
        var show = Show;
        if (post is null || show is null)
        {
            Log.WriteRaw("WARN", "certificate prompt is not configured; rejecting the connection");
            return CertificateDecision.Reject;
        }

        var answered = new ManualResetEventSlim(false);
        var decision = CertificateDecision.Reject;
        lock (Sync)
        {
            _cancelled = false;
            _answered = answered;
        }

        try
        {
            var posted = post(async () =>
            {
                if (_cancelled)
                {
                    answered.Set();
                    return;
                }

                try
                {
                    decision = await show(info);
                }
                catch (Exception ex)
                {
                    Log.WriteRaw("ERROR", $"certificate prompt failed: {ex.Message}");
                }
                finally
                {
                    lock (Sync)
                    {
                        if (ReferenceEquals(_answered, answered))
                            _answered = null;
                    }
                    answered.Set();
                }
            });

            if (!posted)
            {
                Log.WriteRaw("WARN", "certificate prompt cannot reach the UI; rejecting the connection");
                return CertificateDecision.Reject;
            }

            if (!answered.Wait(Timeout))
            {
                Log.WriteRaw("WARN", "certificate prompt timed out; rejecting the connection");
                Cancel();
            }

            Log.WriteRaw("INFO", $"certificate for {info.Endpoint}: {Describe(decision)}");
            return decision;
        }
        catch (Exception ex)
        {
            Log.WriteRaw("ERROR", $"certificate prompt failed: {ex.Message}");
            return CertificateDecision.Reject;
        }
        finally
        {
            lock (Sync)
            {
                if (ReferenceEquals(_answered, answered))
                    _answered = null;
            }
        }
    }

    /// <summary>
    /// Releases a pending prompt. Called before stopping the native session so
    /// <c>srdp_stop</c> does not wait for a human.
    /// </summary>
    public static void Cancel()
    {
        ManualResetEventSlim? answered;
        Action? close;
        lock (Sync)
        {
            _cancelled = true;
            answered = _answered;
            close = CloseOpen;
        }

        try
        {
            close?.Invoke();
        }
        catch (Exception ex)
        {
            Log.WriteRaw("WARN", $"cannot close certificate prompt: {ex.Message}");
        }

        answered?.Set();
    }

    private static string Describe(CertificateDecision decision) => decision switch
    {
        CertificateDecision.Trust => "trusted and stored",
        CertificateDecision.TrustOnce => "trusted for this session",
        _ => "rejected",
    };
}
