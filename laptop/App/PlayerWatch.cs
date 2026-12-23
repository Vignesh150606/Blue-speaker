using BlueSpeaker.Core;
using Windows.Media.Control;

namespace BlueSpeaker.App;

/// <summary>
/// Follows what Windows knows about the player that the media keys control, so that the phone
/// shows the right buttons. Windows shows the same in its own volume panel.
/// </summary>
sealed class PlayerWatch : IDisposable
{
    const int EveryMs = 250;
    readonly Action<PlayerState?> _changed;
    readonly System.Threading.Timer _timer;
    GlobalSystemMediaTransportControlsSessionManager? _manager;
    volatile bool _stopped;

    /// <param name="changed">Called often, also without a change. Null if no player tells Windows about itself.</param>
    public PlayerWatch(Action<PlayerState?> changed)
    {
        _changed = changed;
        _timer = new System.Threading.Timer(_ => Look());
        _timer.Change(0, Timeout.Infinite);
    }

    void Look()
    {
        PlayerState? state = null;
        try
        {
            _manager ??= GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().GetAwaiter().GetResult();
            if (_manager.GetCurrentSession()?.GetPlaybackInfo() is { } info)
                state = new PlayerState(info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
                    info.Controls.IsNextEnabled, info.Controls.IsPreviousEnabled);
        }
        catch (Exception)
        {
            // The player closed just now, or this Windows cannot tell. The phone then goes by the sound.
            _manager = null;
        }
        if (_stopped) return;
        _changed(state);
        try { _timer.Change(EveryMs, Timeout.Infinite); } catch (ObjectDisposedException) { }
    }

    public void Dispose()
    {
        _stopped = true;
        _timer.Dispose();
    }
}
