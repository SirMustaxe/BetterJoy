using BetterJoyForCemu;

namespace BetterJoy.Tests;

public static class NotificationTests
{
    [Test]
    public static void Battery_LowFiresOnceThenCritical()
    {
        var p = new BatteryAlertPolicy();
        Assert.Equal(BatteryAlert.None, p.Evaluate("a", 3, false), "75%");
        Assert.Equal(BatteryAlert.Low, p.Evaluate("a", 1, false), "25%");
        Assert.Equal(BatteryAlert.None, p.Evaluate("a", 1, false), "still 25%: no repeat");
        Assert.Equal(BatteryAlert.Critical, p.Evaluate("a", 0, false), "empty");
        Assert.Equal(BatteryAlert.None, p.Evaluate("a", 0, false), "still empty: no repeat");
    }

    [Test]
    public static void Battery_DirectlyCriticalSkipsLow()
    {
        var p = new BatteryAlertPolicy();
        Assert.Equal(BatteryAlert.Critical, p.Evaluate("a", 0, false));
        Assert.Equal(BatteryAlert.None, p.Evaluate("a", 1, false), "no 'low' after 'critical' in the same discharge");
    }

    [Test]
    public static void Battery_ChargingRearmsAndReportsFull()
    {
        var p = new BatteryAlertPolicy();
        p.Evaluate("a", 1, false);
        Assert.Equal(BatteryAlert.None, p.Evaluate("a", 2, true), "charging");
        Assert.Equal(BatteryAlert.Charged, p.Evaluate("a", 4, true), "full");
        Assert.Equal(BatteryAlert.None, p.Evaluate("a", 4, true), "full once");
        Assert.Equal(BatteryAlert.Low, p.Evaluate("a", 1, false), "new discharge alerts again");
    }

    [Test]
    public static void Battery_ControllersAreIndependent()
    {
        var p = new BatteryAlertPolicy();
        Assert.Equal(BatteryAlert.Low, p.Evaluate("a", 1, false));
        Assert.Equal(BatteryAlert.Low, p.Evaluate("b", 1, false));
        Assert.Equal(BatteryAlert.None, p.Evaluate("", 0, false), "no id: ignored");
    }
}

public static class SyncModeTests
{
    [Test]
    public static void OnlyUnknownControllersAreOffered()
    {
        Assert.True(SyncModeWatcher.IsNewSyncModeController(new BluetoothDeviceEntry { Name = "Pro Controller", Address = 1, IsController = true }), "new controller");
        Assert.False(SyncModeWatcher.IsNewSyncModeController(new BluetoothDeviceEntry { Name = "Pro Controller", Address = 1, IsController = true, Remembered = true }), "already paired");
        Assert.False(SyncModeWatcher.IsNewSyncModeController(new BluetoothDeviceEntry { Name = "Pro Controller", Address = 1, IsController = true, Connected = true }), "connected");
        Assert.False(SyncModeWatcher.IsNewSyncModeController(new BluetoothDeviceEntry { Name = "Headphones", Address = 1, IsController = false }), "not a controller");
        Assert.False(SyncModeWatcher.IsNewSyncModeController(null), "null");
    }
}
