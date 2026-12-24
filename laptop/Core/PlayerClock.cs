namespace BlueSpeaker.Core;

/// <summary>What Windows says about the position in the song. Players update it rarely, some only when something changes.</summary>
/// <param name="Rate">1 is normal speed.</param>
/// <param name="Stamp">When the player gave the position. Only compared, to notice a new one.</param>
/// <param name="AgeMs">How long ago that was.</param>
public readonly record struct PlayerReading(bool Playing, double Rate, long PositionMs, long DurationMs, long Stamp, long AgeMs);

/// <summary>Where the song is right now. A length of 0 means the player does not say.</summary>
public readonly record struct Timeline(uint PositionMs, uint DurationMs, ushort SpeedPercent);

/// <summary>Counts on from the last position the player gave. Times are in milliseconds, by any steady clock.</summary>
public sealed class PlayerClock
{
    /// <summary>Longer than this is a live stream or nonsense.</summary>
    const long MaxDurationMs = 100L * 3600 * 1000;
    /// <summary>How long a player may take to follow a jump before its own position counts again.</summary>
    const int JumpMs = 1500;

    (long Position, long Duration, long Stamp)? _given;
    long _position, _since, _duration, _jumpUntil;
    double _rate;

    public Timeline At(long now) => _duration == 0 ? default
        : new((uint)PositionAt(now), (uint)_duration, (ushort)Math.Round(_rate * 100));

    long PositionAt(long now) => Math.Clamp(_position + (long)((now - _since) * _rate), 0, _duration);

    public void Read(PlayerReading? reading, long now)
    {
        if (reading is not { DurationMs: > 0 and <= MaxDurationMs } r)
        {
            _duration = 0;
            _given = null;
            return;
        }
        double rate = r.Playing ? Math.Clamp(r.Rate, 0, 16) : 0;
        long says = r.PositionMs + (long)(Math.Clamp(r.AgeMs, 0, MaxDurationMs) * rate);
        // Just after a jump, the player may still give the old position.
        bool old = now < _jumpUntil && r.DurationMs == _duration && Math.Abs(says - PositionAt(now)) > JumpMs;
        var given = (r.PositionMs, r.DurationMs, r.Stamp);
        if (old || given == _given)
        {
            // Nothing new. Not every player gives its position when it is paused, so keep our own count.
            _position = PositionAt(now);
        }
        else
        {
            _given = given;
            _position = says;
        }
        _duration = r.DurationMs;
        _since = now;
        _rate = rate;
    }

    /// <summary>The phone asked for this position. Show it at once, although the player needs a moment.</summary>
    public void Jump(long positionMs, long now)
    {
        if (_duration == 0) return;
        _position = Math.Clamp(positionMs, 0, _duration);
        _since = now;
        _jumpUntil = now + JumpMs;
        _given = null; // if the player ignores it, go back to what it says
    }
}
