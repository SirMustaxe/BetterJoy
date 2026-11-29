using System.Net.NetworkInformation;
using System.Numerics;

namespace BetterJoyForCemu.Controller;

/// <summary>
/// What the DSU/Cemuhook motion server needs from a controller. Implemented by Nintendo controllers
/// (<see cref="Joycon"/>) and PlayStation controllers (<see cref="SonyController"/>).
/// </summary>
public interface IMotionPad
{
    /// <summary>DSU slot 0–3.</summary>
    int PadId { get; }

    /// <summary>DSU slot state (2 = connected).</summary>
    int DsuState { get; }

    /// <summary>DSU device model (2 = full gyro).</summary>
    int DsuModel { get; }

    /// <summary>DSU connection type (1 = USB, 2 = Bluetooth).</summary>
    int DsuConnection { get; }

    /// <summary>DSU battery byte.</summary>
    int DsuBattery { get; }

    PhysicalAddress PadMacAddress { get; }

    int PacketCount { get; }

    /// <summary>Motion timestamp in microseconds.</summary>
    ulong MotionTimestamp { get; }

    /// <summary>Acceleration in g, in BetterJoy's axis convention (see UdpServer.ReportToBuffer).</summary>
    Vector3 GetAccel();

    /// <summary>Angular velocity in degrees per second, in BetterJoy's axis convention.</summary>
    Vector3 GetGyro();

    /// <summary>Buttons and sticks in DualShock 4 form (the DSU packet layout is DS4-based).</summary>
    OutputControllerDualShock4InputState GetDs4State();
}
