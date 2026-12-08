using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

public sealed class IosUsbBridgeTests
{
    [Fact]
    public void PortIsSwappedIntoNetworkOrder()
    {
        Assert.Equal(8765, IosUsbBridge.PhonePort);
        Assert.Equal((ushort)15650, IosUsbBridge.SwappedPhonePort); // 0x223D -> 0x3D22
    }

    [Fact]
    public void AuthMatchesTheRfc4231Vector()
    {
        Assert.Equal(
            "f7bc83f430538424b13298e6aa6fb143ef4d59a14946175997479dbc2d1a3cd8",
            IosUsbBridge.Auth("key", "The quick brown fox jumps over the lazy dog"));
    }

    [Fact]
    public void ConnectPlistCarriesTheDeviceAndNetworkOrderPort()
    {
        var xml = IosUsbBridge.ConnectPlist(7);
        Assert.Contains("<key>MessageType</key><string>Connect</string>", xml);
        Assert.Contains("<key>DeviceID</key><integer>7</integer>", xml);
        Assert.Contains("<key>PortNumber</key><integer>15650</integer>", xml);
    }

    [Theory]
    [InlineData("PhoneBox-USB 1 " + "0123456789abcdef" + "0123456789abcdef" + "0123456789abcdef" + "0123456789abcdef", true)]
    [InlineData("PhoneBox-USB 1 " + "ABCDEF" + "0123456789abcdef" + "0123456789abcdef" + "0123456789abcdef" + "0123456789", true)]
    [InlineData("PhoneBox-USB 2 " + "0123456789abcdef" + "0123456789abcdef" + "0123456789abcdef" + "0123456789abcdef", false)]
    [InlineData("PhoneBox-USB 1 short", false)]
    [InlineData("AUTH " + "0123456789abcdef" + "0123456789abcdef" + "0123456789abcdef" + "0123456789abcdef", false)]
    [InlineData("PhoneBox-USB 1 " + "g123456789abcdef" + "0123456789abcdef" + "0123456789abcdef" + "0123456789abcdef", false)]
    public void ChallengeIsVersionedAndA64CharacterHexNonce(string line, bool accepted)
    {
        var ok = IosUsbBridge.TryParseChallenge(line, out var nonce);
        Assert.Equal(accepted, ok);
        Assert.Equal(accepted ? 64 : 0, nonce.Length);
    }

    [Fact]
    public void UppercaseNonceIsNormalised()
    {
        var line = "PhoneBox-USB 1 " + new string('A', 64);
        Assert.True(IosUsbBridge.TryParseChallenge(line, out var nonce));
        Assert.Equal(new string('a', 64), nonce);
    }

    private const string TwoDevices = """
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0"><dict>
        <key>DeviceList</key><array>
        <dict>
        <key>DeviceID</key><integer>4</integer>
        <key>MessageType</key><string>Attached</string>
        <key>Properties</key><dict><key>ConnectionType</key><string>Network</string></dict>
        </dict>
        <dict>
        <key>DeviceID</key><integer>7</integer>
        <key>MessageType</key><string>Attached</string>
        <key>Properties</key><dict><key>ConnectionType</key><string>USB</string></dict>
        </dict>
        </array>
        </dict></plist>
        """;

    [Fact]
    public void UsbDevicesIgnoreExplicitNetworkDevices()
    {
        Assert.Equal([7], IosUsbBridge.UsbDevices(TwoDevices));
    }

    [Fact]
    public void NetworkOnlyDevicesAreNotUsed()
    {
        const string xml = """
            <plist version="1.0"><dict><key>DeviceList</key><array>
            <dict><key>DeviceID</key><integer>4</integer><key>Properties</key>
            <dict><key>DeviceID</key><integer>4</integer><key>ConnectionType</key><string>Network</string></dict></dict>
            </array></dict></plist>
            """;
        Assert.Empty(IosUsbBridge.UsbDevices(xml));
    }

    [Fact]
    public void DeviceWithoutAConnectionTypeIsAFallback()
    {
        const string xml = """
            <plist version="1.0"><dict><key>DeviceList</key><array>
            <dict><key>DeviceID</key><integer>9</integer><key>MessageType</key><string>Attached</string></dict>
            </array></dict></plist>
            """;
        Assert.Equal([9], IosUsbBridge.UsbDevices(xml));
    }

    [Fact]
    public void NoDevicesOrGarbageGivesAnEmptyList()
    {
        Assert.Empty(IosUsbBridge.UsbDevices("<plist version=\"1.0\"><dict><key>DeviceList</key><array/></dict></plist>"));
        Assert.Empty(IosUsbBridge.UsbDevices("not a plist"));
        Assert.Empty(IosUsbBridge.UsbDevices(""));
    }

    [Theory]
    [InlineData("<key>MessageType</key><string>Attached</string><key>DeviceID</key><integer>7</integer><key>Properties</key><dict><key>ConnectionType</key><string>USB</string></dict>", "Attached", 7, true)]
    [InlineData("<key>MessageType</key><string>Attached</string><key>DeviceID</key><integer>4</integer><key>Properties</key><dict><key>ConnectionType</key><string>Network</string></dict>", "Attached", 4, false)]
    [InlineData("<key>MessageType</key><string>Attached</string><key>DeviceID</key><integer>8</integer><key>Properties</key><dict/>", "Attached", 8, true)]
    [InlineData("<key>MessageType</key><string>Attached</string><key>DeviceID</key><integer>9</integer>", "Attached", 9, true)]
    [InlineData("<key>MessageType</key><string>Detached</string><key>DeviceID</key><integer>7</integer>", "Detached", 7, false)]
    public void ParsesUsbmuxDeviceEvents(string fields, string messageType, int deviceId, bool isUsb)
    {
        Assert.True(IosUsbBridge.TryParseEvent($"<plist version=\"1.0\"><dict>{fields}</dict></plist>", out var ev));
        Assert.Equal(new IosUsbBridge.UsbmuxEvent(messageType, deviceId, isUsb), ev);
    }

    [Theory]
    [InlineData("not xml")]
    [InlineData("<plist version=\"1.0\"><dict><key>MessageType</key><string>Result</string><key>Number</key><integer>0</integer></dict></plist>")]
    [InlineData("<plist version=\"1.0\"><dict><key>MessageType</key><string>Changed</string><key>DeviceID</key><integer>7</integer></dict></plist>")]
    [InlineData("<plist version=\"1.0\"><dict><key>MessageType</key><string>Attached</string></dict></plist>")]
    [InlineData("<plist version=\"1.0\"><dict><key>MessageType</key><string>Attached</string><key>DeviceID</key><string>seven</string></dict></plist>")]
    [InlineData("<plist version=\"1.0\"><dict><key>MessageType</key><string>Attached</string><key>DeviceID</key><integer>0</integer></dict></plist>")]
    [InlineData("<plist version=\"1.0\"><dict><key>MessageType</key><string>Detached</string><key>DeviceID</key><integer>-1</integer></dict></plist>")]
    public void IgnoresNonDeviceUsbmuxMessages(string xml)
    {
        Assert.False(IosUsbBridge.TryParseEvent(xml, out _));
    }

    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(8, 2, false)]
    [InlineData(0, 1, false)]
    public async Task RelayTriesAnAvailableDeviceAndReservesAWorkerForOthers(int preferred, int index, bool firstRefuses)
    {
        const string token = "phonebox-test-token";
        var nonce = new string('a', 64);
        var devices = TwoDevices.Replace("</array>", """
            <dict><key>DeviceID</key><integer>8</integer>
            <key>Properties</key><dict><key>ConnectionType</key><string>USB</string></dict></dict>
            </array>
            """, StringComparison.Ordinal);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var ct = timeout.Token;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();

        async Task RunDaemon()
        {
            using (var list = await listener.AcceptTcpClientAsync(ct))
            {
                var peer = list.GetStream();
                Assert.Contains("<string>ListDevices</string>", await ReceivePlist(peer, ct));
                await SendMessage(peer, type: 8, Encoding.UTF8.GetBytes(devices), ct);
            }
            if (firstRefuses)
            {
                using var first = await listener.AcceptTcpClientAsync(ct);
                var peer = first.GetStream();
                Assert.Contains("<key>DeviceID</key><integer>7</integer>", await ReceivePlist(peer, ct));
                await SendMessage(peer, type: 1, [2, 0, 0, 0], ct);
            }

            using var relay = await listener.AcceptTcpClientAsync(ct);
            var stream = relay.GetStream();
            Assert.Contains("<key>DeviceID</key><integer>8</integer>", await ReceivePlist(stream, ct));
            await SendMessage(stream, type: 1, [0, 0, 0, 0], ct);
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"PhoneBox-USB 1 {nonce}\n"), ct);
            using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
            Assert.Equal($"AUTH {IosUsbBridge.Auth(token, nonce)}", await reader.ReadLineAsync(ct));
            await stream.WriteAsync("GO\n"u8.ToArray(), ct);
        }

        async Task<Socket> Connect(CancellationToken cancel)
        {
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                await socket.ConnectAsync(listener.LocalEndpoint, cancel);
                return socket;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        var daemon = RunDaemon();
        var opened = await IosUsbBridge.OpenPipeAsync(Connect, token, preferred, index, ct);
        using var pipe = opened?.Stream;
        Assert.Equal(8, opened?.DeviceId);
        await daemon;
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(65536)]
    public async Task DoesNotStartWhenNoWifiListenerIsActive(int? lanPort)
    {
        var dir = Directory.CreateTempSubdirectory("phonebox-ios-usb-");
        try
        {
            var path = Path.Combine(dir.FullName, "config.json");
            File.WriteAllText(path, JsonSerializer.Serialize(new
            {
                lan = new { enabled = true, port = 8766, token = "phonebox-test-token" },
            }));
            var connectAttempts = 0;
            using var bridge = new IosUsbBridge(
                new ConfigStore(path),
                lanPort,
                NullLogger<IosUsbBridge>.Instance,
                _ =>
                {
                    Interlocked.Increment(ref connectAttempts);
                    throw new InvalidOperationException("must not dial usbmuxd");
                });

            using var ct = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await bridge.StartAsync(ct.Token);
            await bridge.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5), ct.Token);
            await bridge.StopAsync(CancellationToken.None);

            Assert.True(bridge.ExecuteTask.IsCompletedSuccessfully);
            Assert.Equal(0, connectAttempts);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task DoesNotDialUsbmuxdWhileItIsNotThere()
    {
        // Linux starts usbmuxd only while an Apple device is plugged in: without its socket nothing is dialled
        var dir = Directory.CreateTempSubdirectory("phonebox-ios-usb-");
        try
        {
            var path = Path.Combine(dir.FullName, "config.json");
            File.WriteAllText(path, JsonSerializer.Serialize(new
            {
                lan = new { enabled = true, port = 8766, token = "phonebox-test-token" },
            }));
            var connectAttempts = 0;
            var presenceChecks = 0;
            using var bridge = new IosUsbBridge(
                new ConfigStore(path),
                8766,
                NullLogger<IosUsbBridge>.Instance,
                _ =>
                {
                    Interlocked.Increment(ref connectAttempts);
                    throw new InvalidOperationException("must not dial usbmuxd");
                },
                () => { Interlocked.Increment(ref presenceChecks); return false; });

            await bridge.StartAsync(CancellationToken.None);
            var until = DateTime.UtcNow.AddSeconds(5);
            while (Volatile.Read(ref presenceChecks) < 1 && DateTime.UtcNow < until) await Task.Delay(20);
            await bridge.StopAsync(CancellationToken.None);

            Assert.True(presenceChecks >= 1);
            Assert.Equal(0, connectAttempts);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void UsbmuxdIsFoundByItsSocketOnLinuxAndMacOS()
    {
        var expected = OperatingSystem.IsWindows() || File.Exists("/var/run/usbmuxd") || File.Exists("/run/usbmuxd");
        Assert.Equal(expected, IosUsbBridge.UsbmuxdPresent());
    }

    [Fact]
    public async Task DoesNotOpenPipesWhileWifiIsDisabledInConfig()
    {
        var dir = Directory.CreateTempSubdirectory("phonebox-ios-usb-");
        try
        {
            var path = Path.Combine(dir.FullName, "config.json");
            File.WriteAllText(path, JsonSerializer.Serialize(new
            {
                lan = new { enabled = false, port = 8766, token = "phonebox-test-token" },
            }));
            var connectAttempts = 0;
            using var bridge = new IosUsbBridge(
                new ConfigStore(path),
                8766,
                NullLogger<IosUsbBridge>.Instance,
                _ =>
                {
                    Interlocked.Increment(ref connectAttempts);
                    throw new InvalidOperationException("must not dial usbmuxd");
                });

            await bridge.StartAsync(CancellationToken.None);
            await Task.Delay(300);
            await bridge.StopAsync(CancellationToken.None);

            Assert.Equal(0, connectAttempts);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ForwardsAuthenticatedPipeToActiveLanPort()
    {
        const string token = "phonebox-test-token";
        var dir = Directory.CreateTempSubdirectory("phonebox-ios-usb-");
        try
        {
            var path = Path.Combine(dir.FullName, "config.json");
            File.WriteAllText(path, JsonSerializer.Serialize(new
            {
                lan = new { enabled = true, port = 8766, token },
            }));

            using var activeTarget = new TcpListener(IPAddress.Loopback, 0);
            activeTarget.Start();
            var activePort = ((IPEndPoint)activeTarget.LocalEndpoint).Port;
            await using var mux = new FakeUsbmuxd();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var ct = timeout.Token;
            var replyTcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

            var targetTask = Task.Run(async () =>
            {
                using var client = await activeTarget.AcceptTcpClientAsync(ct);
                var stream = client.GetStream();
                var buffer = new byte[4];
                await stream.ReadExactlyAsync(buffer, ct);
                Assert.Equal("ping", Encoding.ASCII.GetString(buffer));
                await stream.WriteAsync("pong"u8.ToArray(), ct);
            }, ct);
            var nonce = new string('b', 64);
            var claimedConnect = 0;
            mux.OnConnect = async (stream, cancel) =>
            {
                if (Interlocked.CompareExchange(ref claimedConnect, 1, 0) != 0)
                {
                    await SendMessage(stream, type: 1, [2, 0, 0, 0], cancel);
                    return;
                }
                await CompleteRelayHandshake(stream, token, nonce, cancel);
                await stream.WriteAsync("ping"u8.ToArray(), cancel);
                var buffer = new byte[4];
                await stream.ReadExactlyAsync(buffer, cancel);
                replyTcs.TrySetResult(Encoding.ASCII.GetString(buffer));
            };

            using var bridge = new IosUsbBridge(
                new ConfigStore(path),
                activePort,
                NullLogger<IosUsbBridge>.Instance,
                mux.ConnectAsync,
                retryDelay: TimeSpan.FromMilliseconds(50));

            await bridge.StartAsync(ct);
            var listener = await mux.NextListenerAsync(ct);
            await listener.SendEventAsync("Attached", 7, "USB", ct);
            var reply = await replyTcs.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
            Assert.Equal("pong", reply);
            await targetTask;

            await bridge.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(2));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task DropsOpenedPipeWithoutDialingWhenWifiIsDisabledBeforeGo()
    {
        const string token = "phonebox-test-token";
        var dir = Directory.CreateTempSubdirectory("phonebox-ios-usb-");
        try
        {
            var path = Path.Combine(dir.FullName, "config.json");
            File.WriteAllText(path, JsonSerializer.Serialize(new
            {
                lan = new { enabled = true, port = 8766, token },
            }));
            var store = new ConfigStore(path);

            using var activeTarget = new TcpListener(IPAddress.Loopback, 0);
            activeTarget.Start();
            var activePort = ((IPEndPoint)activeTarget.LocalEndpoint).Port;
            await using var mux = new FakeUsbmuxd();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var ct = timeout.Token;
            var targetAccepted = 0;
            var pipeClosedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            var targetAcceptTask = Task.Run(async () =>
            {
                while (!ct.IsCancellationRequested)
                {
                    try
                    {
                        using var client = await activeTarget.AcceptTcpClientAsync(ct);
                        Interlocked.Increment(ref targetAccepted);
                    }
                    catch (OperationCanceledException) { break; }
                    catch (ObjectDisposedException) { break; }
                }
            }, ct);
            var nonce = new string('c', 64);
            var claimedConnect = 0;
            mux.OnConnect = async (stream, cancel) =>
            {
                if (Interlocked.CompareExchange(ref claimedConnect, 1, 0) != 0)
                {
                    await SendMessage(stream, type: 1, [2, 0, 0, 0], cancel);
                    return;
                }
                await SendMessage(stream, type: 1, [0, 0, 0, 0], cancel);
                await stream.WriteAsync(Encoding.ASCII.GetBytes($"PhoneBox-USB 1 {nonce}\n"), cancel);
                Assert.Equal($"AUTH {IosUsbBridge.Auth(token, nonce)}", await ReadAsciiLineAsync(stream, cancel));
                Assert.Null(store.Save(JsonSerializer.Serialize(new
                {
                    lan = new { enabled = false, port = 8766, token },
                })));
                await stream.WriteAsync("GO\n"u8.ToArray(), cancel);
                await WaitForEofAsync(stream, pipeClosedTcs, cancel);
            };

            using var bridge = new IosUsbBridge(
                store,
                activePort,
                NullLogger<IosUsbBridge>.Instance,
                mux.ConnectAsync,
                retryDelay: TimeSpan.FromMilliseconds(50));

            await bridge.StartAsync(ct);
            var listener = await mux.NextListenerAsync(ct);
            await listener.SendEventAsync("Attached", 7, "USB", ct);
            await pipeClosedTcs.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
            await Task.Delay(100, ct);
            Assert.Equal(0, Volatile.Read(ref targetAccepted));

            await bridge.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(2));
            timeout.Cancel();
            try { await targetAcceptTask; } catch (OperationCanceledException) { }
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task IdleListenMakesOnlyOneUsbmuxdConnectionWithNoAttachedUsbDevices()
    {
        var dir = Directory.CreateTempSubdirectory("phonebox-ios-usb-");
        try
        {
            var store = WriteConfig(dir, enabled: true);
            await using var mux = new FakeUsbmuxd();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var bridge = new IosUsbBridge(store, 8766, NullLogger<IosUsbBridge>.Instance,
                mux.ConnectAsync, retryDelay: TimeSpan.FromMilliseconds(50));

            await bridge.StartAsync(timeout.Token);
            var listener = await mux.NextListenerAsync(timeout.Token);
            await listener.SendEventAsync("Attached", 4, "Network", timeout.Token);
            await Task.Delay(350, timeout.Token);

            Assert.Equal(1, mux.DialCount);
            Assert.Equal(1, mux.ListenCount);
            Assert.Equal(0, mux.ConnectCount);
            Assert.Equal(0, mux.ListDevicesCount);
            await bridge.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(2));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task AttachingAndDetachingUsbDeviceStartsAndParksRelayWorkers()
    {
        const string token = "phonebox-test-token";
        var dir = Directory.CreateTempSubdirectory("phonebox-ios-usb-");
        try
        {
            var store = WriteConfig(dir, enabled: true, token);
            using var target = new TcpListener(IPAddress.Loopback, 0);
            target.Start();
            var targetPort = ((IPEndPoint)target.LocalEndpoint).Port;
            await using var mux = new FakeUsbmuxd();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var ct = timeout.Token;
            var claimed = 0;
            var pong = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var peerEof = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            var targetTask = Task.Run(async () =>
            {
                using var peer = await target.AcceptTcpClientAsync(ct);
                var stream = peer.GetStream();
                var request = new byte[4];
                await stream.ReadExactlyAsync(request, ct);
                Assert.Equal("ping", Encoding.ASCII.GetString(request));
                await stream.WriteAsync("pong"u8.ToArray(), ct);
                var one = new byte[1];
                while (await stream.ReadAsync(one, ct) > 0) { }
            }, ct);

            mux.OnConnect = async (stream, cancel) =>
            {
                if (Interlocked.CompareExchange(ref claimed, 1, 0) != 0)
                {
                    await SendMessage(stream, type: 1, [2, 0, 0, 0], cancel);
                    return;
                }
                await CompleteRelayHandshake(stream, token, new string('d', 64), cancel);
                await stream.WriteAsync("ping"u8.ToArray(), cancel);
                var response = new byte[4];
                await stream.ReadExactlyAsync(response, cancel);
                Assert.Equal("pong", Encoding.ASCII.GetString(response));
                pong.TrySetResult();
                await WaitForEofAsync(stream, peerEof, cancel);
            };

            using var bridge = new IosUsbBridge(store, targetPort, NullLogger<IosUsbBridge>.Instance,
                mux.ConnectAsync, retryDelay: TimeSpan.FromMilliseconds(50));
            await bridge.StartAsync(ct);
            var listener = await mux.NextListenerAsync(ct);
            Assert.Equal(1, mux.DialCount);
            await listener.SendEventAsync("Attached", 7, "USB", ct);
            await pong.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            await listener.SendEventAsync("Detached", 7, null, ct);
            await peerEof.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            await targetTask.WaitAsync(TimeSpan.FromSeconds(5), ct);

            await Task.Delay(100, ct);
            var parkedAt = mux.ConnectCount;
            await Task.Delay(200, ct);
            Assert.Equal(parkedAt, mux.ConnectCount);
            Assert.Equal(1, mux.ListenCount);
            Assert.Equal(0, mux.ListDevicesCount);
            await bridge.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(2));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ListenDisconnectClearsDevicesAndReconnectsSingleWatcher()
    {
        const string token = "phonebox-test-token";
        var dir = Directory.CreateTempSubdirectory("phonebox-ios-usb-");
        try
        {
            var store = WriteConfig(dir, enabled: true, token);
            using var target = new TcpListener(IPAddress.Loopback, 0);
            target.Start();
            var targetPort = ((IPEndPoint)target.LocalEndpoint).Port;
            await using var mux = new FakeUsbmuxd();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var ct = timeout.Token;
            var claimed = 0;
            var relayReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var peerEof = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            var targetTask = Task.Run(async () =>
            {
                using var peer = await target.AcceptTcpClientAsync(ct);
                relayReady.TrySetResult();
                var one = new byte[1];
                while (await peer.GetStream().ReadAsync(one, ct) > 0) { }
            }, ct);
            mux.OnConnect = async (stream, cancel) =>
            {
                if (Interlocked.CompareExchange(ref claimed, 1, 0) != 0)
                {
                    await SendMessage(stream, type: 1, [2, 0, 0, 0], cancel);
                    return;
                }
                await CompleteRelayHandshake(stream, token, new string('e', 64), cancel);
                await WaitForEofAsync(stream, peerEof, cancel);
            };

            using var bridge = new IosUsbBridge(store, targetPort, NullLogger<IosUsbBridge>.Instance,
                mux.ConnectAsync, retryDelay: TimeSpan.FromMilliseconds(50));
            await bridge.StartAsync(ct);
            var first = await mux.NextListenerAsync(ct);
            await first.SendEventAsync("Attached", 7, "USB", ct);
            await relayReady.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            first.Disconnect();
            await peerEof.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            await targetTask.WaitAsync(TimeSpan.FromSeconds(5), ct);
            _ = await mux.NextListenerAsync(ct);

            Assert.Equal(2, mux.ListenCount);
            Assert.Equal(0, mux.ListDevicesCount);
            await Task.Delay(100, ct);
            var withoutStaleDevice = mux.ConnectCount;
            await Task.Delay(200, ct);
            Assert.Equal(withoutStaleDevice, mux.ConnectCount);
            await bridge.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(2));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task WifiDisabledWhileListenIdleStopsDialingWhenDeviceAttaches()
    {
        const string token = "phonebox-test-token";
        var dir = Directory.CreateTempSubdirectory("phonebox-ios-usb-");
        try
        {
            var store = WriteConfig(dir, enabled: true, token);
            await using var mux = new FakeUsbmuxd();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var bridge = new IosUsbBridge(store, 8766, NullLogger<IosUsbBridge>.Instance,
                mux.ConnectAsync, retryDelay: TimeSpan.FromMilliseconds(50));

            await bridge.StartAsync(timeout.Token);
            var listener = await mux.NextListenerAsync(timeout.Token);
            Assert.Null(store.Save(JsonSerializer.Serialize(new
            {
                lan = new { enabled = false, port = 8766, token },
            })));
            await listener.SendEventAsync("Attached", 7, "USB", timeout.Token);
            await Task.Delay(250, timeout.Token);

            Assert.Equal(1, mux.DialCount);
            Assert.Equal(1, mux.ListenCount);
            Assert.Equal(0, mux.ConnectCount);
            Assert.Equal(0, mux.ListDevicesCount);
            await bridge.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(2));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    private static ConfigStore WriteConfig(DirectoryInfo dir, bool enabled, string token = "phonebox-test-token")
    {
        var path = Path.Combine(dir.FullName, "config.json");
        File.WriteAllText(path, JsonSerializer.Serialize(new
        {
            lan = new { enabled, port = 8766, token },
        }));
        return new ConfigStore(path);
    }

    private static async Task CompleteRelayHandshake(
        NetworkStream stream, string token, string nonce, CancellationToken ct)
    {
        await SendMessage(stream, type: 1, [0, 0, 0, 0], ct);
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"PhoneBox-USB 1 {nonce}\n"), ct);
        Assert.Equal($"AUTH {IosUsbBridge.Auth(token, nonce)}", await ReadAsciiLineAsync(stream, ct));
        await stream.WriteAsync("GO\n"u8.ToArray(), ct);
    }

    private static async Task WaitForEofAsync(
        NetworkStream stream, TaskCompletionSource observed, CancellationToken ct)
    {
        try
        {
            var one = new byte[1];
            while (await stream.ReadAsync(one, ct) > 0) { }
            observed.TrySetResult();
        }
        catch (Exception ex) when (ex is IOException or SocketException)
        {
            observed.TrySetResult();
        }
    }

    private static string EventPlist(string messageType, int deviceId, string? connectionType)
    {
        var properties = connectionType is null
            ? ""
            : $"<key>Properties</key><dict><key>ConnectionType</key><string>{connectionType}</string></dict>";
        return $"<plist version=\"1.0\"><dict><key>MessageType</key><string>{messageType}</string>" +
            $"<key>DeviceID</key><integer>{deviceId}</integer>{properties}</dict></plist>";
    }

    private sealed class FakeUsbmuxd : IAsyncDisposable
    {
        private const string ListenResult = """
            <plist version="1.0"><dict><key>MessageType</key><string>Result</string>
            <key>Number</key><integer>0</integer></dict></plist>
            """;

        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly ConcurrentBag<TcpClient> _clients = [];
        private readonly ConcurrentBag<Task> _handlers = [];
        private readonly Channel<ListenPeer> _listeners = Channel.CreateUnbounded<ListenPeer>();
        private readonly Task _accept;
        private int _dialCount;
        private int _listenCount;
        private int _connectCount;
        private int _listDevicesCount;

        public FakeUsbmuxd()
        {
            _listener.Start();
            _accept = AcceptAsync();
        }

        public Func<NetworkStream, CancellationToken, Task>? OnConnect { get; set; }
        public int DialCount => Volatile.Read(ref _dialCount);
        public int ListenCount => Volatile.Read(ref _listenCount);
        public int ConnectCount => Volatile.Read(ref _connectCount);
        public int ListDevicesCount => Volatile.Read(ref _listDevicesCount);

        public async Task<Socket> ConnectAsync(CancellationToken ct)
        {
            Interlocked.Increment(ref _dialCount);
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                await socket.ConnectAsync(_listener.LocalEndpoint, ct);
                return socket;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        public async Task<ListenPeer> NextListenerAsync(CancellationToken ct) =>
            await _listeners.Reader.ReadAsync(ct);

        private async Task AcceptAsync()
        {
            while (!_stop.IsCancellationRequested)
            {
                try
                {
                    var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                    _clients.Add(client);
                    _handlers.Add(HandleAsync(client));
                }
                catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { break; }
            }
        }

        private async Task HandleAsync(TcpClient client)
        {
            using (client)
            {
                try
                {
                    var stream = client.GetStream();
                    var plist = await ReceivePlist(stream, _stop.Token);
                    if (plist.Contains("<string>Listen</string>", StringComparison.Ordinal))
                    {
                        Interlocked.Increment(ref _listenCount);
                        await SendMessage(stream, 8, Encoding.UTF8.GetBytes(ListenResult), _stop.Token);
                        await _listeners.Writer.WriteAsync(new ListenPeer(client), _stop.Token);
                        await Task.Delay(Timeout.InfiniteTimeSpan, _stop.Token);
                    }
                    else if (plist.Contains("<string>Connect</string>", StringComparison.Ordinal))
                    {
                        Interlocked.Increment(ref _connectCount);
                        if (OnConnect is { } connect) await connect(stream, _stop.Token);
                        else await SendMessage(stream, 1, [2, 0, 0, 0], _stop.Token);
                    }
                    else if (plist.Contains("<string>ListDevices</string>", StringComparison.Ordinal))
                    {
                        Interlocked.Increment(ref _listDevicesCount);
                    }
                }
                catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
                catch (ObjectDisposedException) when (_stop.IsCancellationRequested) { }
                catch (IOException) when (_stop.IsCancellationRequested) { }
            }
        }

        public async ValueTask DisposeAsync()
        {
            _stop.Cancel();
            _listener.Stop();
            foreach (var client in _clients) client.Dispose();
            await _accept;
            try { await Task.WhenAll(_handlers); }
            catch (OperationCanceledException) { }
            _stop.Dispose();
        }
    }

    private sealed class ListenPeer(TcpClient client)
    {
        public Task SendEventAsync(string messageType, int deviceId, string? connectionType, CancellationToken ct) =>
            SendMessage(client.GetStream(), 8, Encoding.UTF8.GetBytes(EventPlist(messageType, deviceId, connectionType)), ct);

        public void Disconnect() => client.Dispose();
    }

    private static async Task<string> ReadAsciiLineAsync(NetworkStream stream, CancellationToken ct)
    {
        var one = new byte[1];
        var bytes = new List<byte>(128);
        while (true)
        {
            var read = await stream.ReadAsync(one.AsMemory(0, 1), ct);
            if (read == 0) break;
            if (one[0] == (byte)'\n') break;
            bytes.Add(one[0]);
        }
        return Encoding.ASCII.GetString(bytes.ToArray());
    }

    private static async Task<string> ReceivePlist(NetworkStream stream, CancellationToken ct)
    {
        var header = new byte[16];
        await stream.ReadExactlyAsync(header, ct);
        var payload = new byte[BinaryPrimitives.ReadInt32LittleEndian(header) - header.Length];
        await stream.ReadExactlyAsync(payload, ct);
        return Encoding.UTF8.GetString(payload);
    }

    private static async Task SendMessage(NetworkStream stream, uint type, byte[] payload, CancellationToken ct)
    {
        var header = new byte[16];
        BinaryPrimitives.WriteInt32LittleEndian(header, header.Length + payload.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8), type);
        await stream.WriteAsync(header, ct);
        await stream.WriteAsync(payload, ct);
    }
}
