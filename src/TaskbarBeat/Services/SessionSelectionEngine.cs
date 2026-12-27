namespace TaskbarBeat.Services;

public readonly record struct SessionCandidate(
    string SourceId,
    bool IsPlaying,
    bool HasTitle,
    bool IsSystemCurrent);

public readonly record struct SessionPinState(
    string? PinnedSourceId,
    bool PinnedWasPlaying,
    DateTimeOffset PinnedAtUtc)
{
    public static readonly SessionPinState None = new(null, false, DateTimeOffset.MinValue);
}

public readonly record struct SessionSelectionResult(
    int SelectedIndex,
    SessionPinState NextPinState);

/// <summary>
/// Pure, deterministic selector that automatically yields from paused or closed sessions
/// back to actively playing background players (e.g. pausing YouTube returns to playing Spotify)
/// while honoring a brief manual pin hold when the user intentionally inspects a paused app.
/// </summary>
public static class SessionSelectionEngine
{
    public static readonly TimeSpan ManualPausedPinHold = TimeSpan.FromSeconds(6);

    public static SessionSelectionResult Select(
        IReadOnlyList<SessionCandidate> candidates,
        SessionPinState pinState,
        DateTimeOffset nowUtc)
    {
        if (candidates.Count == 0)
        {
            return new SessionSelectionResult(-1, SessionPinState.None);
        }

        // Prefer the system current session if it is playing; otherwise pick the first playing session.
        int anyPlayingIdx = -1;
        for (int i = 0; i < candidates.Count; i++)
        {
            if (!candidates[i].IsPlaying) continue;
            if (candidates[i].IsSystemCurrent)
            {
                anyPlayingIdx = i;
                break;
            }
            if (anyPlayingIdx < 0)
            {
                anyPlayingIdx = i;
            }
        }

        if (!string.IsNullOrEmpty(pinState.PinnedSourceId))
        {
            int pinnedIdx = -1;
            for (int i = 0; i < candidates.Count; i++)
            {
                if (string.Equals(candidates[i].SourceId, pinState.PinnedSourceId, StringComparison.OrdinalIgnoreCase))
                {
                    pinnedIdx = i;
                    break;
                }
            }

            if (pinnedIdx >= 0)
            {
                if (candidates[pinnedIdx].IsPlaying)
                {
                    var nextPin = pinState.PinnedWasPlaying
                        ? pinState
                        : pinState with { PinnedWasPlaying = true };
                    return new SessionSelectionResult(pinnedIdx, nextPin);
                }

                if (anyPlayingIdx < 0)
                {
                    return new SessionSelectionResult(pinnedIdx, pinState);
                }

                // Pinned session is paused while another session is actively playing:
                // - If it was playing and just paused (e.g. paused YouTube), yield immediately.
                // - If the user just manually selected a paused app, hold briefly then yield.
                if (pinState.PinnedWasPlaying || (nowUtc - pinState.PinnedAtUtc) >= ManualPausedPinHold)
                {
                    return new SessionSelectionResult(anyPlayingIdx, SessionPinState.None);
                }

                return new SessionSelectionResult(pinnedIdx, pinState);
            }
        }

        if (anyPlayingIdx >= 0)
        {
            return new SessionSelectionResult(anyPlayingIdx, SessionPinState.None);
        }

        // Nothing playing: prefer system current with a real title, then any with a title, then system current, then index 0.
        int fallbackIdx = -1;
        int firstWithTitleIdx = -1;
        int systemCurrentIdx = -1;

        for (int i = 0; i < candidates.Count; i++)
        {
            var c = candidates[i];
            if (c.IsSystemCurrent && systemCurrentIdx < 0) systemCurrentIdx = i;
            if (c.HasTitle && firstWithTitleIdx < 0) firstWithTitleIdx = i;
            if (c.IsSystemCurrent && c.HasTitle)
            {
                fallbackIdx = i;
                break;
            }
        }

        if (fallbackIdx < 0) fallbackIdx = firstWithTitleIdx;
        if (fallbackIdx < 0) fallbackIdx = systemCurrentIdx;
        if (fallbackIdx < 0) fallbackIdx = 0;

        return new SessionSelectionResult(fallbackIdx, SessionPinState.None);
    }
}
