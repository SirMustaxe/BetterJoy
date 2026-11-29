using System.Net.NetworkInformation;
using BetterJoyForCemu.Controller;

namespace BetterJoyForCemu;

/// <summary>DSU motion-server view of a Nintendo controller (see <see cref="IMotionPad"/>).</summary>
public partial class Joycon : IMotionPad
{
    int IMotionPad.PadId => PadId;
    int IMotionPad.DsuState => constate;
    int IMotionPad.DsuModel => model;
    int IMotionPad.DsuConnection => connection;
    int IMotionPad.DsuBattery => battery;
    PhysicalAddress IMotionPad.PadMacAddress => PadMacAddress;
    int IMotionPad.PacketCount => packetCounter;
    ulong IMotionPad.MotionTimestamp => Timestamp;
    OutputControllerDualShock4InputState IMotionPad.GetDs4State() => MapToDualShock4Input(this);
}
