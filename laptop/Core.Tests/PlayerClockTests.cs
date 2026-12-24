using BlueSpeaker.Core;
using Xunit;

public sealed class PlayerClockTests
{
    readonly PlayerClock _clock = new();

    static PlayerReading Reading(long position, long age, bool playing = true, long stamp = 1, long duration = 200_000, double rate = 1) =>
        new(playing, rate, position, duration, stamp, age);

    [Fact]
    public void CountsOnFromAnOldPosition()
    {
        _clock.Read(Reading(36, 82_000), 1000);
        Assert.Equal(new Timeline(82_036, 200_000, 100), _clock.At(1000));
        Assert.Equal(83_036u, _clock.At(2000).PositionMs);
        _clock.Read(Reading(36, 83_000), 2000);
        Assert.Equal(83_036u, _clock.At(2000).PositionMs);
        Assert.Equal(200_000u, _clock.At(999_999).PositionMs); // never past the end
        _clock.Read(Reading(1000, 1000, stamp: 2, rate: 2), 5000);
        Assert.Equal(new Timeline(3000 + 200, 200_000, 200), _clock.At(5100));
    }

    [Fact]
    public void PauseHoldsThePositionEvenIfThePlayerGivesNone()
    {
        _clock.Read(Reading(0, 10_000), 0);
        _clock.Read(Reading(0, 11_000, playing: false), 1000);
        Assert.Equal(new Timeline(11_000, 200_000, 0), _clock.At(9000));
        _clock.Read(Reading(0, 20_000), 10_000); // plays again
        Assert.Equal(12_000u, _clock.At(11_000).PositionMs);
        _clock.Read(Reading(50_000, 3000, playing: false, stamp: 2), 12_000); // this one does give it
        Assert.Equal(50_000u, _clock.At(12_000).PositionMs);
    }

    [Fact]
    public void AJumpShowsAtOnceAndOldPositionsDoNotUndoIt()
    {
        _clock.Read(Reading(0, 10_000), 0);
        _clock.Jump(100_000, 100);
        _clock.Read(Reading(0, 10_350), 350);
        Assert.Equal(100_250u, _clock.At(350).PositionMs);
        _clock.Read(Reading(100_010, 100, stamp: 2), 600);
        Assert.Equal(100_110u, _clock.At(600).PositionMs);

        _clock.Jump(5000, 1000); // and one that the player ignores
        _clock.Read(Reading(100_010, 2100, stamp: 2), 2600);
        Assert.Equal(102_110u, _clock.At(2600).PositionMs);
    }

    [Fact]
    public void NoLengthMeansNoTimeline()
    {
        _clock.Read(Reading(0, 0), 0);
        foreach (long duration in new[] { 0, -5, long.MaxValue })
        {
            _clock.Read(Reading(0, 0, duration: duration), 10);
            Assert.Equal(default, _clock.At(10));
        }
        _clock.Read(null, 20);
        _clock.Jump(1000, 30);
        Assert.Equal(default, _clock.At(30));
    }
}
