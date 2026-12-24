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
    readonly Action<PlayerState?, PlayerReading?> _changed;
    readonly System.Threading.Timer _timer;
    GlobalSystemMediaTransportControlsSessionManager? _manager;
    volatile bool _stopped;

    /// <param name="changed">Called often, also without a change. Null if no player tells Windows about itself.</param>
    public PlayerWatch(Action<PlayerState?, PlayerReading?> changed)
    {
        _changed = changed;
        _timer = new System.Threading.Timer(_ => Look());
        _timer.Change(0, Timeout.Infinite);
    }

    void Look()
    {
        PlayerState? state = null;
        PlayerReading? reading = null;
        try
        {
            _manager ??= GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().GetAwaiter().GetResult();
            if (_manager.GetCurrentSession() is { } session && session.GetPlaybackInfo() is { } info)
            {
                state = new PlayerState(info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
                    info.Controls.IsNextEnabled, info.Controls.IsPreviousEnabled, info.Controls.IsPlaybackPositionEnabled);
                var line = session.GetTimelineProperties();
                // A player that never gave a time leaves a year long ago. Its position is then all there is.
                double age = line.LastUpdatedTime.Year < 2000 ? 0 : (DateTimeOffset.UtcNow - line.LastUpdatedTime).TotalMilliseconds;
                reading = new PlayerReading(state.Value.Playing, info.PlaybackRate ?? 1,
                    (long)(line.Position - line.StartTime).TotalMilliseconds, (long)(line.EndTime - line.StartTime).TotalMilliseconds,
                    line.LastUpdatedTime.Ticks, (long)age);
            }
        }
        catch (Exception)
        {
            // The player closed just now, or this Windows cannot tell. The phone then goes by the sound.
            _manager = null;
        }
        if (_stopped) return;
        _changed(state, reading);
        try { _timer.Change(EveryMs, Timeout.Infinite); } catch (ObjectDisposedException) { }
    }

    /// <summary>Makes the player go on from another position. One that cannot simply stays where it is.</summary>
    public void Jump(long positionMs) => Task.Run(async () =>
    {
        try
        {
            if (_manager?.GetCurrentSession() is not { } session) return;
            var line = session.GetTimelineProperties();
            TimeSpan to = line.StartTime + TimeSpan.FromMilliseconds(positionMs);
            if (line.MaxSeekTime > line.MinSeekTime)
                to = TimeSpan.FromTicks(Math.Clamp(to.Ticks, line.MinSeekTime.Ticks, line.MaxSeekTime.Ticks));
            await session.TryChangePlaybackPositionAsync(to.Ticks);
        }
        catch (Exception)
        {
            // The player closed just now. The phone hears where things are a moment later.
        }
    });

    public void Dispose()
    {
        _stopped = true;
        _timer.Dispose();
    }
}
