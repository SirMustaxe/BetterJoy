using System;

namespace BetterJoyForCemu;

/// <summary>What the auto power-off should do right now.</summary>
public enum InactivityAction
{
    None,
    Warn,
    PowerOff
}

/// <summary>
/// Auto power-off logic shared by all controllers. Activity = any button change or a real stick movement
/// (beyond <see cref="StickActivityThreshold"/> from the last position that counted, so stick drift or a resting
/// thumb does not keep the controller awake forever). A warning fires once, <see cref="WarnBefore"/> before the
/// power-off (only for timeouts of 2 minutes or more); any activity cancels it. Pure logic with an explicit clock,
/// so it is unit-tested.
/// </summary>
public sealed class InactivityTracker
{
    /// <summary>Stick travel (normalised -1..1) that counts as using the controller.</summary>
    public const float StickActivityThreshold = 0.15f;
    public static readonly TimeSpan WarnBefore = TimeSpan.FromMinutes(1);

    private readonly object _sync = new();
    private DateTime _lastActivity;
    private readonly float[] _reference = new float[4]; // last counted position: left X/Y, right X/Y
    private bool _warned;

    public InactivityTracker(DateTime now) => _lastActivity = now;

    /// <summary>Time of the last activity (UTC).</summary>
    public DateTime LastActivity
    {
        get { lock (_sync) return _lastActivity; }
    }

    /// <summary>A button was pressed or released.</summary>
    public void Touch(DateTime now)
    {
        lock (_sync)
        {
            _lastActivity = now;
            _warned = false;
        }
    }

    /// <summary>Feeds the current stick positions (normalised); counts as activity only on a real movement.</summary>
    public void ObserveSticks(float leftX, float leftY, float rightX, float rightY, DateTime now)
    {
        lock (_sync)
        {
            bool moved = Math.Abs(leftX - _reference[0]) > StickActivityThreshold
                || Math.Abs(leftY - _reference[1]) > StickActivityThreshold
                || Math.Abs(rightX - _reference[2]) > StickActivityThreshold
                || Math.Abs(rightY - _reference[3]) > StickActivityThreshold;
            if (!moved) return;
            _reference[0] = leftX;
            _reference[1] = leftY;
            _reference[2] = rightX;
            _reference[3] = rightY;
            _lastActivity = now;
            _warned = false;
        }
    }

    /// <summary>
    /// Decides for <paramref name="timeoutMinutes"/> (≤ 0 = never): Warn once a minute before, then PowerOff.
    /// After PowerOff the tracker resets, so a controller that stays connected is not powered off again at once.
    /// </summary>
    public InactivityAction Evaluate(DateTime now, int timeoutMinutes)
    {
        if (timeoutMinutes <= 0) return InactivityAction.None;
        lock (_sync)
        {
            TimeSpan idle = now - _lastActivity;
            TimeSpan timeout = TimeSpan.FromMinutes(timeoutMinutes);
            if (idle >= timeout)
            {
                _lastActivity = now;
                _warned = false;
                return InactivityAction.PowerOff;
            }
            if (!_warned && timeout >= TimeSpan.FromMinutes(2) && idle >= timeout - WarnBefore)
            {
                _warned = true;
                return InactivityAction.Warn;
            }
            return InactivityAction.None;
        }
    }
}
