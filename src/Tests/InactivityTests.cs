using System;
using BetterJoyForCemu;

namespace BetterJoy.Tests;

public static class InactivityTests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    [Test]
    public static void WarnsAMinuteBeforeThenPowersOff()
    {
        var t = new InactivityTracker(T0);
        Assert.Equal(InactivityAction.None, t.Evaluate(T0.AddMinutes(3), 5), "3 of 5 min");
        Assert.Equal(InactivityAction.Warn, t.Evaluate(T0.AddMinutes(4), 5), "1 min before");
        Assert.Equal(InactivityAction.None, t.Evaluate(T0.AddMinutes(4.5), 5), "warn only once");
        Assert.Equal(InactivityAction.PowerOff, t.Evaluate(T0.AddMinutes(5), 5), "timeout");
        Assert.Equal(InactivityAction.None, t.Evaluate(T0.AddMinutes(5.1), 5), "reset after power-off");
    }

    [Test]
    public static void ButtonsCancelTheCountdown()
    {
        var t = new InactivityTracker(T0);
        Assert.Equal(InactivityAction.Warn, t.Evaluate(T0.AddMinutes(4), 5));
        t.Touch(T0.AddMinutes(4.2));
        Assert.Equal(InactivityAction.None, t.Evaluate(T0.AddMinutes(5), 5), "button press restarted the timer");
        Assert.Equal(InactivityAction.Warn, t.Evaluate(T0.AddMinutes(8.3), 5), "warns again after a new idle period");
    }

    [Test]
    public static void StickMovementCountsButDriftDoesNot()
    {
        var t = new InactivityTracker(T0);
        // Small drift/noise around the centre: not activity.
        for (int i = 1; i <= 40; i++) t.ObserveSticks(0.05f, -0.04f, 0.03f, 0f, T0.AddSeconds(i * 6));
        Assert.Equal(InactivityAction.Warn, t.Evaluate(T0.AddMinutes(4), 5), "drift does not keep it awake");

        // Driving with the stick only: activity.
        t.ObserveSticks(0.8f, 0f, 0f, 0f, T0.AddMinutes(4.5));
        Assert.Equal(InactivityAction.None, t.Evaluate(T0.AddMinutes(5), 5), "stick movement restarted the timer");
        Assert.Equal(T0.AddMinutes(4.5), t.LastActivity);
    }

    [Test]
    public static void HeldStickPositionIsNotActivity()
    {
        var t = new InactivityTracker(T0);
        t.ObserveSticks(1f, 0f, 0f, 0f, T0.AddSeconds(1));          // pushed once
        t.ObserveSticks(1f, 0f, 0f, 0f, T0.AddMinutes(4));           // still held (e.g. rubber band): no change
        Assert.Equal(InactivityAction.Warn, t.Evaluate(T0.AddMinutes(4).AddSeconds(1), 5), "a stick held in place is not use");
    }

    [Test]
    public static void ShortTimeoutsAndNeverDoNotWarn()
    {
        var t = new InactivityTracker(T0);
        Assert.Equal(InactivityAction.None, t.Evaluate(T0.AddHours(5), -1), "never");
        Assert.Equal(InactivityAction.None, t.Evaluate(T0.AddHours(5), 0), "never (0)");
        var shortOne = new InactivityTracker(T0);
        Assert.Equal(InactivityAction.PowerOff, shortOne.Evaluate(T0.AddMinutes(1), 1), "1 min: no warning, straight off");
    }
}
