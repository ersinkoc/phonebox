using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

public sealed class BatteryParsingTests
{
    [Fact]
    public void MacHidIdentityUsesTheSerialFromTheSameEntry()
    {
        var devices = BatteryMonitor.MacHidBatteries("""
            +-o Mouse
              "Product" = "Magic Mouse"
              "BatteryPercent" = 30
              "SerialNumber" = "first"
            +-o Mouse
              "SerialNumber" = "second"
              "BatteryPercent" = 40
              "Product" = "Magic Mouse"
            """).ToList();
        Assert.Equal([30, 40], devices.Select(d => d.Level));
        Assert.All(devices, d => Assert.Matches("^[0-9a-f]{32}$", d.Id));
        Assert.NotEqual(devices[0].Id, devices[1].Id);
    }

    [Fact]
    public void MacBluetoothKeepsSeparateDevicesOfTheSameModel()
    {
        using var doc = JsonDocument.Parse("""
            {"SPBluetoothDataType":[{"device_connected":[
              {"Buds":{"device_address":"AA:AA:AA:AA:AA:AA","device_batteryLevelMain":"35%"}},
              {"Buds":{"device_address":"BB:BB:BB:BB:BB:BB","device_batteryLevelMain":"80%"}}
            ]}]}
            """);
        var devices = new List<DeviceBattery>();
        BatteryMonitor.AddMacBluetoothBatteries(doc.RootElement, devices);
        Assert.Equal([35, 80], devices.Select(d => d.Level));
        Assert.NotEqual(devices[0].Id, devices[1].Id);
    }

    [Fact]
    public void MacBluetoothKeepsValidLevelsAndDevicesAroundMalformedEntries()
    {
        using var doc = JsonDocument.Parse("""
            {
              "SPBluetoothDataType": [
                {"device_connected": [
                  {"AirPods A":{"device_batteryLevelMain":"72%"}},
                  {"Unknown":{"device_batteryLevelMain":{}}},
                  {"AirPods B":{"device_batteryLevelLeft":false,"device_batteryLevelRight":"48%","device_batteryLevelMain":"60%"}},
                  null,
                  {"Malformed":0},
                  {"MX Keys":{"device_batteryLevelMain":"18%"}}
                ]},
                {"device_connected":null},
                {"device_connected":[{"Headset Z":{"device_batteryLevelMain":"25%"}}]}
              ]
            }
            """);
        var devices = new List<DeviceBattery> { new("MX Keys", 80, "keyboard", null) };

        BatteryMonitor.AddMacBluetoothBatteries(doc.RootElement, devices);

        Assert.Equal([
            new DeviceBattery("MX Keys", 80, "keyboard", null),
            new DeviceBattery("AirPods A", 72, "headphones", null),
            new DeviceBattery("AirPods B", 48, "headphones", null),
            new DeviceBattery("Headset Z", 25, "headphones", null)
        ], devices);
    }
}
