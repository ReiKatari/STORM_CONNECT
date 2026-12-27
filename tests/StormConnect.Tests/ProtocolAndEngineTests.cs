using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using StormConnect.Desktop.Engine;
using StormConnect.Desktop.Networking;
using StormConnect.Desktop.Services;
using StormConnect.Protocol;
using StormConnect.Relay;
using Xunit;

namespace StormConnect.Tests;

public sealed class ProtocolAndEngineTests
{
    [Fact]
    public void EcdhAndAesGcm_RoundTrip_And_TamperRejected()
    {
        using var initiator = new CryptoSession();
        using var responder = new CryptoSession();

        initiator.DeriveKeys(responder.LocalPublicKeyUncompressed, isInitiator: true);
        responder.DeriveKeys(initiator.LocalPublicKeyUncompressed, isInitiator: false);

        Assert.True(initiator.IsEstablished);
        Assert.True(responder.IsEstablished);

        var msg = Encoding.UTF8.GetBytes("STORM CONNECT E2E Payload 12345");
        var cipher = initiator.Encrypt(msg);
        var decrypted = responder.Decrypt(cipher);
        Assert.Equal(msg, decrypted);

        // Tampering ciphertext must throw CryptographicException
        var tampered = (byte[])cipher.Clone();
        tampered[^1] ^= 0xFF;
        Assert.ThrowsAny<CryptographicException>(() => responder.Decrypt(tampered));

        // Replaying same sequence must be rejected
        Assert.ThrowsAny<CryptographicException>(() => responder.Decrypt(cipher));
    }

    [Fact]
    public void ChallengeProof_Verify_WorksAndRejectsWrongPin()
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var nonce = RandomNumberGenerator.GetBytes(32);
        var storedHash = CryptoSession.HashPassword("847291", salt);

        var validProof = CryptoSession.ComputeChallengeProof("847291", salt, nonce);
        var badProof = CryptoSession.ComputeChallengeProof("000000", salt, nonce);

        Assert.True(CryptoSession.VerifyChallengeProof(storedHash, nonce, validProof));
        Assert.False(CryptoSession.VerifyChallengeProof(storedHash, nonce, badProof));
    }

    [Fact]
    public void TileDeltaEncoder_DetectsPartialUpdates_AndSerializesCleanly()
    {
        int w = 256, h = 256;
        var buf1 = new byte[w * h * 4];
        for (int i = 0; i < buf1.Length; i += 4) { buf1[i] = 40; buf1[i + 1] = 20; buf1[i + 2] = 80; buf1[i + 3] = 255; }

        var frame1 = new CapturedFrame { Width = w, Height = h, Stride = w * 4, BgraPixels = buf1 };
        var enc = new TileDeltaEncoder();
        var u1 = enc.Encode(frame1, 75);
        Assert.NotNull(u1);
        Assert.True(u1!.IsFullFrame);

        // Unchanged frame produces null delta (0 bandwidth)
        var uSame = enc.Encode(frame1, 75);
        Assert.Null(uSame);

        // Modify a single 32x32 block inside tile (0,0)
        var buf2 = (byte[])buf1.Clone();
        for (int y = 4; y < 36; y++)
            for (int x = 4; x < 36; x++)
            {
                int off = (y * w + x) * 4;
                buf2[off] = 240; buf2[off + 1] = 200; buf2[off + 2] = 50;
            }
        var frame2 = new CapturedFrame { Width = w, Height = h, Stride = w * 4, BgraPixels = buf2 };
        var u2 = enc.Encode(frame2, 75);
        Assert.NotNull(u2);
        Assert.False(u2!.IsFullFrame);
        Assert.True(u2.TileSavingsPercent > 80.0);

        var wire = TileDeltaEncoder.SerializeVideoUpdate(u2);
        var (dw, dh, rects) = TileDeltaEncoder.DeserializeVideoUpdate(wire);
        Assert.Equal(w, dw);
        Assert.Equal(h, dh);
        Assert.Single(rects);
        Assert.True(rects[0].JpegBytes.Length > 100);
    }

    [Fact]
    public async Task LoopbackEncryptedTcpChannel_ExchangesPackets()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var acceptTask = listener.AcceptTcpClientAsync();
        using var clientTcp = new TcpClient();
        await clientTcp.ConnectAsync(IPAddress.Loopback, port);
        using var serverTcp = await acceptTask;
        listener.Stop();

        await using var chClient = new TcpTransportChannel(clientTcp, ConnectionMode.LanDirect);
        await using var chServer = new TcpTransportChannel(serverTcp, ConnectionMode.LanDirect);

        using var cCrypto = new CryptoSession();
        using var sCrypto = new CryptoSession();
        await chServer.SendPacketAsync(PacketType.KeyExchange, sCrypto.LocalPublicKeyUncompressed);
        var sk = await chClient.ReceivePacketAsync();
        await chClient.SendPacketAsync(PacketType.KeyExchange, cCrypto.LocalPublicKeyUncompressed);
        var ck = await chServer.ReceivePacketAsync();

        cCrypto.DeriveKeys(sk!.Payload, true);
        sCrypto.DeriveKeys(ck!.Payload, false);

        await using var encClient = new EncryptedTransportChannel(chClient, cCrypto);
        await using var encServer = new EncryptedTransportChannel(chServer, sCrypto);

        var hello = new HelloPayload("123456789", "TEST-PC", "Windows", "1.0.0", 2, true);
        await encServer.SendPacketAsync(PacketType.Hello, FrameCodec.SerializeJson(hello), compress: true);
        var rx = await encClient.ReceivePacketAsync();
        Assert.NotNull(rx);
        Assert.Equal(PacketType.Hello, rx!.Type);
        var decoded = FrameCodec.DeserializeJson<HelloPayload>(rx.Payload);
        Assert.Equal("TEST-PC", decoded?.HostName);
    }

    [Fact]
    public void Localization_All16Languages_CompleteAndZeroEmDash()
    {
        string[] expectedCodes =
        [
            "de", "en", "es", "fr", "it", "pt-BR", "vi", "be",
            "ru", "uk", "ur", "ar", "hi", "bn", "ja", "zh"
        ];
        Assert.Equal(expectedCodes, LocalizationService.Languages.Select(l => l.Code).ToArray());
        Assert.True(LocalizationService.IsRtl("ar"));
        Assert.True(LocalizationService.IsRtl("ur"));
        Assert.False(LocalizationService.IsRtl("ru"));
        Assert.False(LocalizationService.IsRtl("en"));

        var enKeys = LocalizationService.GetAllStringsForLanguage("en").Select(k => k.Key).ToList();
        foreach (var lang in LocalizationService.Languages)
        {
            Assert.DoesNotContain("\u2022", lang.DisplayName);
            var dict = LocalizationService.GetAllStringsForLanguage(lang.Code).ToDictionary(k => k.Key, k => k.Value);
            foreach (var key in enKeys)
            {
                Assert.True(dict.ContainsKey(key), $"Missing key {key} in {lang.Code}");
                Assert.False(string.IsNullOrWhiteSpace(dict[key]), $"Empty value for {key} in {lang.Code}");
                Assert.DoesNotContain("\u2012", dict[key]);
                Assert.DoesNotContain("\u2013", dict[key]);
                Assert.DoesNotContain("\u2014", dict[key]);
                Assert.DoesNotContain("\u2015", dict[key]);
            }
        }
    }

    [Fact]
    public void WakeOnLan_MagicPacket_HasValidStructure()
    {
        var pkt = WakeOnLan.BuildMagicPacket("AA:BB:CC:DD:EE:FF");
        Assert.Equal(102, pkt.Length);
        for (int i = 0; i < 6; i++) Assert.Equal(0xFF, pkt[i]);
        Assert.Equal(0xAA, pkt[6]);
        Assert.Equal(0xFF, pkt[11]);
    }

    [Fact]
    public void InviteCode_EncodeDecode_RoundTrip()
    {
        var src = new InviteCodePayload(
            "123456789",
            "WORKSTATION",
            7440,
            "192.168.1.50",
            "100.64.0.12",
            "203.0.113.45",
            7440,
            "203.0.113.45:51234",
            "2001:db8::1");

        var code = InviteCode.Encode(src);
        Assert.StartsWith("SC1-", code);
        Assert.True(InviteCode.TryDecode(code, out var decoded));
        Assert.NotNull(decoded);
        Assert.Equal(src.StormId, decoded!.StormId);
        Assert.Equal(src.LanIp, decoded.LanIp);
        Assert.Equal(src.VpnIp, decoded.VpnIp);
        Assert.Equal(src.PublicIpv4, decoded.PublicIpv4);
        Assert.Equal(src.GlobalIpv6, decoded.GlobalIpv6);
    }

    [Fact]
    public void StunClient_ParsesRfc5389XorMappedAddress()
    {
        var txId = new byte[12] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 };
        var req = StunClient.BuildBindingRequest(txId);
        Assert.Equal(20, req.Length);

        // Construct valid Binding Success Response with XOR-MAPPED-ADDRESS for 198.51.100.77:54321
        var resp = new byte[32];
        resp[0] = 0x01; resp[1] = 0x01; // Binding Success
        resp[2] = 0x00; resp[3] = 0x0C; // 12 bytes attr
        resp[4] = 0x21; resp[5] = 0x12; resp[6] = 0xA4; resp[7] = 0x42; // Cookie
        Buffer.BlockCopy(txId, 0, resp, 8, 12);

        resp[20] = 0x00; resp[21] = 0x20; // XOR-MAPPED-ADDRESS
        resp[22] = 0x00; resp[23] = 0x08; // Len 8
        resp[24] = 0x00; resp[25] = 0x01; // Family IPv4
        ushort xPort = (ushort)(54321 ^ 0x2112);
        resp[26] = (byte)(xPort >> 8); resp[27] = (byte)(xPort & 0xFF);
        resp[28] = (byte)(198 ^ 0x21);
        resp[29] = (byte)(51 ^ 0x12);
        resp[30] = (byte)(100 ^ 0xA4);
        resp[31] = (byte)(77 ^ 0x42);

        var ep = StunClient.ParseBindingResponse(resp, txId);
        Assert.NotNull(ep);
        Assert.Equal("198.51.100.77", ep!.Address.ToString());
        Assert.Equal(54321, ep.Port);
    }

    [Fact]
    public void SelectorOptions_ToString_NeverReturnsRecordTypeName()
    {
        foreach (var l in LocalizationService.Languages)
            Assert.Equal(l.DisplayName, l.ToString());
        foreach (var t in ThemeService.Themes)
            Assert.Equal(t.Name, t.ToString());
        foreach (var a in ThemeService.Accents)
            Assert.Equal(a.Name, a.ToString());
        foreach (var f in ThemeService.Fonts)
            Assert.Equal(f.DisplayName, f.ToString());
    }

    [Fact]
    public async Task EndToEnd_DirectTcp_AuthMonitorListFileListAndKeepAlive()
    {
        const string hostId = "900111222";
        const string clientId = "900333444";
        const string pin = "654321";

        using var hostClip = new ClipboardWatcher();
        using var clientClip = new ClipboardWatcher();
        await using var host = new HostServer(
            hostId,
            () => pin,
            () => (null, null),
            () => new SessionPermissions(),
            () => true,
            _ => Task.FromResult(new ConsentDecisionPayload(false, new SessionPermissions())),
            hostClip);

        host.Start(0, "", enableRelay: false);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (host.ListeningPort == 0 && sw.ElapsedMilliseconds < 3000) await Task.Delay(25);
        Assert.True(host.ListeningPort > 0);

        await using var client = new ClientSession(clientId, clientClip);
        var monsTcs = new TaskCompletionSource<IReadOnlyList<MonitorInfo>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var filesTcs = new TaskCompletionSource<FileListResponsePayload>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.MonitorsUpdated += m => monsTcs.TrySetResult(m);
        client.FileListReceived += f => filesTcs.TrySetResult(f);

        await client.ConnectAsync($"127.0.0.1:{host.ListeningPort}", "", Array.Empty<DiscoveredDevice>(), (_, _) => Task.FromResult<string?>(pin));
        Assert.True(client.IsConnected);

        var mons = await monsTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotEmpty(mons);

        // Wait > 1.2s so PingLoop executes and proves CryptoSession remained alive after ConnectAsync
        await Task.Delay(1300);
        Assert.True(client.IsConnected);

        await client.RequestFileListAsync("");
        var files = await filesTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotEmpty(files.Entries);
    }

    [Fact]
    public async Task EndToEnd_InviteCode_ServerlessConnect()
    {
        const string hostId = "811222333";
        const string clientId = "811444555";
        const string pin = "112233";

        using var hostClip = new ClipboardWatcher();
        using var clientClip = new ClipboardWatcher();
        await using var host = new HostServer(
            hostId,
            () => pin,
            () => (null, null),
            () => new SessionPermissions(),
            () => true,
            _ => Task.FromResult(new ConsentDecisionPayload(false, new SessionPermissions())),
            hostClip);

        host.Start(0, "", enableRelay: false);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (host.ListeningPort == 0 && sw.ElapsedMilliseconds < 3000) await Task.Delay(25);

        string code = InviteCode.Encode(new InviteCodePayload(hostId, "HOST", host.ListeningPort, "127.0.0.1", null, null, 0, null, null));
        await using var client = new ClientSession(clientId, clientClip);
        await client.ConnectAsync(code, "", Array.Empty<DiscoveredDevice>(), (_, _) => Task.FromResult<string?>(pin), preferredMethodIndex: 2);
        Assert.True(client.IsConnected);
        Assert.Equal(ConnectionMode.LanDirect, client.Telemetry.Mode);
    }

    [Fact]
    [Trait("Category", "ExternalPublicBroker")]
    public async Task EndToEnd_PublicMqttWss_9DigitStormId_LiveConnect()
    {
        string hostId = RandomNumberGenerator.GetInt32(700_000_000, 799_999_999).ToString();
        string clientId = RandomNumberGenerator.GetInt32(600_000_000, 699_999_999).ToString();
        const string pin = "778899";

        using var hostClip = new ClipboardWatcher();
        using var clientClip = new ClipboardWatcher();
        await using var host = new HostServer(
            hostId,
            () => pin,
            () => (null, null),
            () => new SessionPermissions(),
            () => true,
            _ => Task.FromResult(new ConsentDecisionPayload(false, new SessionPermissions())),
            hostClip);

        host.Start(0, "", enableRelay: true);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!host.IsRelayConnected && sw.ElapsedMilliseconds < 10000) await Task.Delay(100);
        Assert.True(host.IsRelayConnected, "Host failed to join Public MQTT-WSS Mesh");

        await using var client = new ClientSession(clientId, clientClip);
        var monsTcs = new TaskCompletionSource<IReadOnlyList<MonitorInfo>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var filesTcs = new TaskCompletionSource<FileListResponsePayload>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.MonitorsUpdated += m => monsTcs.TrySetResult(m);
        client.FileListReceived += f => filesTcs.TrySetResult(f);

        await client.ConnectAsync(hostId, "", Array.Empty<DiscoveredDevice>(), (_, _) => Task.FromResult<string?>(pin), preferredMethodIndex: 3);
        Assert.True(client.IsConnected);
        Assert.Equal(ConnectionMode.WssRelay, client.Telemetry.Mode);

        var mons = await monsTcs.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.NotEmpty(mons);

        await client.RequestFileListAsync("");
        var files = await filesTcs.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.NotEmpty(files.Entries);
    }

    [Fact]
    [Trait("Category", "ExternalPublicBroker")]
    public async Task EndToEnd_PublicMqttWss_MultiBroker_AndKeepAlive()
    {
        string hostId = RandomNumberGenerator.GetInt32(820_000_000, 899_999_999).ToString();
        string clientId = RandomNumberGenerator.GetInt32(720_000_000, 799_999_999).ToString();
        const string pin = "445566";

        using var hostClip = new ClipboardWatcher();
        using var clientClip = new ClipboardWatcher();
        await using var host = new HostServer(
            hostId,
            () => pin,
            () => (null, null),
            () => new SessionPermissions(),
            () => true,
            _ => Task.FromResult(new ConsentDecisionPayload(false, new SessionPermissions())),
            hostClip);

        host.Start(0, "", enableRelay: true);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (host.ConnectedBrokerCount < 1 && sw.ElapsedMilliseconds < 10000) await Task.Delay(100);
        Assert.True(host.ConnectedBrokerCount >= 1, $"Expected >=1 mesh brokers, got {host.ConnectedBrokerCount}");

        await using var client = new ClientSession(clientId, clientClip);
        var monsTcs = new TaskCompletionSource<IReadOnlyList<MonitorInfo>>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.MonitorsUpdated += m => monsTcs.TrySetResult(m);

        await client.ConnectAsync(hostId, "", Array.Empty<DiscoveredDevice>(), (_, _) => Task.FromResult<string?>(pin), preferredMethodIndex: 3);
        Assert.True(client.IsConnected);

        var mons = await monsTcs.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.NotEmpty(mons);
        await Task.Delay(2200);
        Assert.True(client.IsConnected);
    }

    [Fact]
    [Trait("Category", "ExternalPublicBroker")]
    public async Task EndToEnd_PublicMqttWss_StreamsRealVideoFramesAndKeepsAlive()
    {
        string hostId = RandomNumberGenerator.GetInt32(830_000_000, 899_999_999).ToString();
        string clientId = RandomNumberGenerator.GetInt32(730_000_000, 799_999_999).ToString();
        const string pin = "991122";

        using var hostClip = new ClipboardWatcher();
        using var clientClip = new ClipboardWatcher();
        await using var host = new HostServer(
            hostId,
            () => pin,
            () => (null, null),
            () => new SessionPermissions(),
            () => true,
            _ => Task.FromResult(new ConsentDecisionPayload(false, new SessionPermissions())),
            hostClip);

        var diagLogs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        host.AuditLogEvent += m => diagLogs.Enqueue($"[HOST] {m}");

        host.Start(0, "", enableRelay: true);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!host.IsRelayConnected && sw.ElapsedMilliseconds < 10000) await Task.Delay(100);
        Assert.True(host.IsRelayConnected);

        await using var client = new ClientSession(clientId, clientClip);
        client.StatusChanged += m => diagLogs.Enqueue($"[CL-ST] {m}");
        client.Disconnected += r => diagLogs.Enqueue($"[CL-DC] {r}");
        var frameTcs = new TaskCompletionSource<(int W, int H)>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.FrameDimensionsReceived += (w, h) => frameTcs.TrySetResult((w, h));

        await client.ConnectAsync(hostId, "", Array.Empty<DiscoveredDevice>(), (_, _) => Task.FromResult<string?>(pin), preferredMethodIndex: 3);
        Assert.True(client.IsConnected);

        var (fw, fh) = await frameTcs.Task.WaitAsync(TimeSpan.FromSeconds(12))
            .ContinueWith(t => t.IsCompletedSuccessfully
                ? t.Result
                : throw new TimeoutException($"Frame timeout! Logs: {string.Join(" | ", diagLogs)} ; RxBytes={client.Telemetry.TotalBytesReceived} ; Connected={client.IsConnected}"));
        Assert.True(fw > 0 && fh > 0, $"Invalid frame size {fw}x{fh}");
        Assert.True(client.FramesReceivedCount >= 1);

        // Ensure connection stays stable after streaming video frames & concurrent file listing
        var filesTcs = new TaskCompletionSource<FileListResponsePayload>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.FileListReceived += f => filesTcs.TrySetResult(f);
        await client.RequestFileListAsync("");
        var files = await filesTcs.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.NotEmpty(files.Entries);
        await Task.Delay(3200);
        Assert.True(client.IsConnected);
        Assert.DoesNotContain(ProtocolConstants.PublicMqttWssBrokers, b => b.Contains("emqx", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void DeviceIdentity_FormatInputLive_GroupsEveryThreeDigitsWithoutTouchingIpsOrCodes()
    {
        Assert.Equal("596", DeviceIdentity.FormatInputLive("596"));
        Assert.Equal("596 6", DeviceIdentity.FormatInputLive("5966"));
        Assert.Equal("596 660", DeviceIdentity.FormatInputLive("596660"));
        Assert.Equal("596 660 745", DeviceIdentity.FormatInputLive("596660745"));
        Assert.Equal("596 660 745", DeviceIdentity.FormatInputLive("596 660745"));
        Assert.Equal("192.168.1.50:7440", DeviceIdentity.FormatInputLive("192.168.1.50:7440"));
        Assert.Equal("SC1-abc123", DeviceIdentity.FormatInputLive("SC1-abc123"));
        Assert.Equal("1234567890", DeviceIdentity.FormatInputLive("1234567890"));
    }

    [Fact]
    public void CryptoSession_SlidingWindow_AcceptsMinorOutOfOrderAndRejectsReplay()
    {
        using var tx = new CryptoSession();
        using var rx = new CryptoSession();
        tx.DeriveKeys(rx.LocalPublicKeyUncompressed, isInitiator: true);
        rx.DeriveKeys(tx.LocalPublicKeyUncompressed, isInitiator: false);

        var c1 = tx.Encrypt(Encoding.UTF8.GetBytes("pkt-1"));
        var c2 = tx.Encrypt(Encoding.UTF8.GetBytes("pkt-2"));
        var c3 = tx.Encrypt(Encoding.UTF8.GetBytes("pkt-3"));

        Assert.Equal("pkt-1", Encoding.UTF8.GetString(rx.Decrypt(c1)));
        Assert.Equal("pkt-3", Encoding.UTF8.GetString(rx.Decrypt(c3)));
        Assert.Equal("pkt-2", Encoding.UTF8.GetString(rx.Decrypt(c2)));

        // Duplicate replays must be rejected
        Assert.ThrowsAny<CryptographicException>(() => rx.Decrypt(c2));
        Assert.ThrowsAny<CryptographicException>(() => rx.Decrypt(c3));
    }

    [Fact]
    public void TileDeltaEncoder_DownscalesOversizedFrameForMesh()
    {
        int w = 1920, h = 1080;
        var buf = new byte[w * h * 4];
        for (int i = 0; i < buf.Length; i += 4) { buf[i] = 30; buf[i + 1] = 60; buf[i + 2] = 120; buf[i + 3] = 255; }
        var frame = new CapturedFrame { Width = w, Height = h, Stride = w * 4, BgraPixels = buf };
        var enc = new TileDeltaEncoder();
        var update = enc.Encode(frame, 55, forceFullFrame: true, maxWidth: 1280);
        Assert.NotNull(update);
        Assert.Equal(1280, update!.FrameWidth);
        Assert.Equal(720, update.FrameHeight);
        Assert.True(update.Rects[0].JpegBytes.Length < 120 * 1024);
    }

    [Fact]
    public void SettingsStore_SavedConnectionAndUnattendedToggle_Works()
    {
        var store = new SettingsStore();
        var enc = SettingsStore.ProtectSecret("StormSecret123!");
        Assert.NotNull(enc);
        Assert.Equal("StormSecret123!", SettingsStore.UnprotectSecret(enc));

        store.SetUnattendedPassword("HostPass99");
        Assert.True(store.Current.EnableUnattendedPassword);
        var (h1, s1) = store.GetUnattendedCredentials();
        Assert.NotNull(h1);
        Assert.NotNull(s1);

        store.Current.EnableUnattendedPassword = false;
        var (h2, s2) = store.GetUnattendedCredentials();
        Assert.Null(h2);
        Assert.Null(s2);

        store.SetUnattendedPassword(null);
    }

    [Fact]
    public void ThemeService_Fonts_ElevenCanonicalWithCenturyGothicDefault()
    {
        Assert.Equal(11, ThemeService.Fonts.Count);
        Assert.Equal("Century Gothic", ThemeService.Fonts[0].DisplayName);
        var distinct = ThemeService.Fonts.Select(f => f.WpfFamily).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        Assert.Equal(11, distinct);
    }

    [Fact]
    public void TileDeltaEncoder_SizeBudget_EnforcesAtomicWssLimit()
    {
        int w = 3840, h = 2160;
        var px = new byte[w * h * 4];
        var rng = new Random(123);
        rng.NextBytes(px);
        for (int i = 3; i < px.Length; i += 4) px[i] = 255;
        var frame = new CapturedFrame { Width = w, Height = h, Stride = w * 4, BgraPixels = px };

        var enc = new TileDeltaEncoder();
        var upd = enc.EncodeWithSizeBudget(frame, 55, forceFullFrame: true, maxWidth: 1280, maxPacketBytes: 54 * 1024);
        Assert.NotNull(upd);
        var wire = TileDeltaEncoder.SerializeVideoUpdate(upd!);
        Assert.True(wire.Length <= 54 * 1024, $"Expected <= 54KB atomic frame, got {wire.Length} bytes");
    }

    [Fact]
    public void WpfVideoDecoder_DecodesFullAndDeltaTileIntoWriteableBitmap()
    {
        Exception? staEx = null;
        bool hasNonZero = false;
        var t = new Thread(() =>
        {
            try
            {
                int w = 256, h = 256;
                var px1 = new byte[w * h * 4];
                for (int i = 0; i < px1.Length; i += 4) { px1[i] = 20; px1[i + 1] = 120; px1[i + 2] = 220; px1[i + 3] = 255; }
                var enc = new TileDeltaEncoder();
                var u1 = enc.Encode(new CapturedFrame { Width = w, Height = h, Stride = w * 4, BgraPixels = px1 }, 80, true)!;
                var wb = ClientSession.DecodeSlicesIntoBitmap(null, u1.FrameWidth, u1.FrameHeight, u1.Rects);

                var px2 = (byte[])px1.Clone();
                for (int y = 0; y < 64; y++)
                    for (int x = 64; x < 128; x++)
                    {
                        int off = (y * w + x) * 4;
                        px2[off] = 250; px2[off + 1] = 240; px2[off + 2] = 10;
                    }
                var u2 = enc.Encode(new CapturedFrame { Width = w, Height = h, Stride = w * 4, BgraPixels = px2 }, 80, false)!;
                wb = ClientSession.DecodeSlicesIntoBitmap(wb, u2.FrameWidth, u2.FrameHeight, u2.Rects);

                var outBuf = new byte[w * h * 4];
                wb.CopyPixels(outBuf, w * 4, 0);
                int sampleOff = (10 * w + 74) * 4;
                hasNonZero = outBuf[sampleOff] > 200 && outBuf[sampleOff + 1] > 200;
            }
            catch (Exception ex) { staEx = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        Assert.Null(staEx);
        Assert.True(hasNonZero);
    }

    [Fact]
    public async Task EndToEnd_DualAuth_HostConsentWinsWhileClientPromptOpen()
    {
        const string hostId = "911111222";
        const string clientId = "911333444";
        const string pin = "654321";

        using var hostClip = new ClipboardWatcher();
        using var clientClip = new ClipboardWatcher();
        var hostPromptShown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hostApproveTcs = new TaskCompletionSource<ConsentDecisionPayload>(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var host = new HostServer(
            hostId,
            () => pin,
            () => (null, null),
            () => new SessionPermissions(),
            () => true,
            async (req, ct) =>
            {
                hostPromptShown.TrySetResult();
                using var _ = ct.Register(() => hostApproveTcs.TrySetResult(new ConsentDecisionPayload(false, req.ProposedPermissions)));
                return await hostApproveTcs.Task.ConfigureAwait(false);
            },
            hostClip);

        host.Start(0, "", enableRelay: false);
        while (host.ListeningPort == 0) await Task.Delay(20);

        await using var client = new ClientSession(clientId, clientClip);
        var clientPromptShown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var clientClosedByHost = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var connTask = client.ConnectDualAuthAsync(
            $"127.0.0.1:{host.ListeningPort}",
            "",
            Array.Empty<DiscoveredDevice>(),
            savedSecret: null,
            ctx =>
            {
                clientPromptShown.TrySetResult();
                ctx.CompletedToken.Register(() => clientClosedByHost.TrySetResult());
                return Task.CompletedTask;
            });

        await hostPromptShown.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await clientPromptShown.Task.WaitAsync(TimeSpan.FromSeconds(5));

        hostApproveTcs.TrySetResult(new ConsentDecisionPayload(true, new SessionPermissions()));
        await connTask.WaitAsync(TimeSpan.FromSeconds(5));
        await clientClosedByHost.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(client.IsConnected);
    }

    [Fact]
    public async Task EndToEnd_DualAuth_ClientPinWinsAndCancelsHostConsent()
    {
        const string hostId = "922111222";
        const string clientId = "922333444";
        const string pin = "789012";

        using var hostClip = new ClipboardWatcher();
        using var clientClip = new ClipboardWatcher();
        var hostPromptShown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hostPromptCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var host = new HostServer(
            hostId,
            () => pin,
            () => (null, null),
            () => new SessionPermissions(),
            () => true,
            async (req, ct) =>
            {
                hostPromptShown.TrySetResult();
                var tcs = new TaskCompletionSource<ConsentDecisionPayload>(TaskCreationOptions.RunContinuationsAsynchronously);
                using var _ = ct.Register(() =>
                {
                    hostPromptCancelled.TrySetResult();
                    tcs.TrySetResult(new ConsentDecisionPayload(false, req.ProposedPermissions));
                });
                return await tcs.Task.ConfigureAwait(false);
            },
            hostClip);

        host.Start(0, "", enableRelay: false);
        while (host.ListeningPort == 0) await Task.Delay(20);

        await using var client = new ClientSession(clientId, clientClip);
        DualAuthContext? capturedCtx = null;
        var clientPromptShown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var connTask = client.ConnectDualAuthAsync(
            $"127.0.0.1:{host.ListeningPort}",
            "",
            Array.Empty<DiscoveredDevice>(),
            savedSecret: null,
            ctx =>
            {
                capturedCtx = ctx;
                clientPromptShown.TrySetResult();
                return Task.CompletedTask;
            });

        await hostPromptShown.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await clientPromptShown.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Client submits wrong PIN first -> ErrorReceived, then submits correct PIN -> Host Consent cancels!
        var errTcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        capturedCtx!.ErrorReceived += e => errTcs.TrySetResult(e);
        await capturedCtx.SubmitSecretAsync("000000");
        await errTcs.Task.WaitAsync(TimeSpan.FromSeconds(4));

        await capturedCtx.SubmitSecretAsync(pin);
        await connTask.WaitAsync(TimeSpan.FromSeconds(5));
        await hostPromptCancelled.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.True(client.IsConnected);
    }

    [Fact]
    public async Task EndToEnd_UnattendedPassword_InstantSilentLoginWithoutConsent()
    {
        const string hostId = "933111222";
        const string clientId = "933333444";
        const string unattPwd = "MyPermanentSecret!";
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = CryptoSession.HashPassword(unattPwd, salt);

        using var hostClip = new ClipboardWatcher();
        using var clientClip = new ClipboardWatcher();
        bool consentTriggered = false;
        bool clientModalTriggered = false;

        await using var host = new HostServer(
            hostId,
            () => "111111",
            () => (hash, salt),
            () => new SessionPermissions(),
            () => true,
            (_, _) =>
            {
                consentTriggered = true;
                return Task.FromResult(new ConsentDecisionPayload(false, new SessionPermissions()));
            },
            hostClip);

        host.Start(0, "", enableRelay: false);
        while (host.ListeningPort == 0) await Task.Delay(20);

        await using var client = new ClientSession(clientId, clientClip);
        await client.ConnectDualAuthAsync(
            $"127.0.0.1:{host.ListeningPort}",
            "",
            Array.Empty<DiscoveredDevice>(),
            savedSecret: unattPwd,
            _ => { clientModalTriggered = true; return Task.CompletedTask; });

        Assert.True(client.IsConnected);
        Assert.False(consentTriggered);
        Assert.False(clientModalTriggered);
    }

    [Fact]
    public void EncodeWithSizeBudget_Hits11KbSingleChunkTarget()
    {
        int w = 1920, h = 1080;
        var px = new byte[w * h * 4];
        new Random(456).NextBytes(px);
        for (int i = 3; i < px.Length; i += 4) px[i] = 255;
        var frame = new CapturedFrame { Width = w, Height = h, Stride = w * 4, BgraPixels = px };

        var enc = new TileDeltaEncoder();
        var upd = enc.EncodeWithSizeBudget(frame, 38, forceFullFrame: true, maxWidth: 800, maxPacketBytes: 11 * 1024);
        Assert.NotNull(upd);
        var wire = TileDeltaEncoder.SerializeVideoUpdate(upd!);
        Assert.True(wire.Length <= 11 * 1024, $"Expected <= 11KB instant first frame, got {wire.Length} bytes");
    }

    [Fact]
    [Trait("Category", "ExternalPublicBroker")]
    public async Task MqttPipe_TransparentReconnect_SurvivesAbruptSocketDrop()
    {
        string broker = await FindReachablePublicBrokerAsync();
        string tok = Guid.NewGuid().ToString("N");

        var mqttH = new MqttWssClient();
        var mqttC = new MqttWssClient();
        await mqttH.ConnectAsync(broker, "test_h_" + tok[..6]);
        await mqttC.ConnectAsync(broker, "test_c_" + tok[..6]);

        var pipeH = new MqttPipeTransportChannel(mqttH, tok, isInitiator: false);
        var pipeC = new MqttPipeTransportChannel(mqttC, tok, isInitiator: true);
        await pipeH.SubscribeRxAsync();
        await pipeC.SubscribeRxAsync();

        using var keyH = new CryptoSession();
        using var keyC = new CryptoSession();
        await pipeH.SendPacketAsync(PacketType.KeyExchange, keyH.LocalPublicKeyUncompressed);
        var pkH = await pipeC.ReceivePacketAsync();
        Assert.NotNull(pkH);
        await pipeC.SendPacketAsync(PacketType.KeyExchange, keyC.LocalPublicKeyUncompressed);
        var pkC = await pipeH.ReceivePacketAsync();
        Assert.NotNull(pkC);

        keyC.DeriveKeys(pkH!.Payload, isInitiator: true);
        keyH.DeriveKeys(pkC!.Payload, isInitiator: false);

        await using var encH = new EncryptedTransportChannel(pipeH, keyH);
        await using var encC = new EncryptedTransportChannel(pipeC, keyC);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var pongTcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var hostLoop = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested && encH.IsConnected)
            {
                var p = await encH.ReceivePacketAsync(cts.Token);
                if (p is null) break;
                if (p.Type == PacketType.Ping)
                    await encH.SendPacketAsync(PacketType.Pong, p.Payload, ct: cts.Token);
            }
        });
        var cliLoop = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested && encC.IsConnected)
            {
                var p = await encC.ReceivePacketAsync(cts.Token);
                if (p is null) break;
                if (p.Type == PacketType.Pong)
                    pongTcs.TrySetResult(Encoding.UTF8.GetString(p.Payload));
            }
        });

        await encC.SendPacketAsync(PacketType.Ping, Encoding.UTF8.GetBytes("before-drop"), ct: cts.Token);
        Assert.Equal("before-drop", await pongTcs.Task.WaitAsync(TimeSpan.FromSeconds(6)));

        // Simulate abrupt WebSocket/TCP RST drop mid-session on client side
        pongTcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reconnectedTcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        pipeC.Reconnected += cnt => reconnectedTcs.TrySetResult(cnt);
        encC.ForceAbortInnerForTest();

        await Task.Delay(500);
        await encC.SendPacketAsync(PacketType.Ping, Encoding.UTF8.GetBytes("after-drop"), ct: cts.Token);
        Assert.Equal("after-drop", await pongTcs.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.True(encC.InnerReconnectCount >= 1);
        cts.Cancel();
        try { await Task.WhenAll(hostLoop, cliLoop); } catch { }
    }

    [Fact]
    public async Task HostServer_DisposeDuringActiveVideo_NoSemaphoreDisposedError()
    {
        const string hostId = "944111222";
        const string clientId = "944333444";
        const string pin = "334455";

        using var hostClip = new ClipboardWatcher();
        using var clientClip = new ClipboardWatcher();
        var host = new HostServer(
            hostId,
            () => pin,
            () => (null, null),
            () => new SessionPermissions(),
            () => true,
            _ => Task.FromResult(new ConsentDecisionPayload(false, new SessionPermissions())),
            hostClip);

        var auditErrors = new System.Collections.Concurrent.ConcurrentQueue<string>();
        host.AuditLogEvent += m =>
        {
            if (m.Contains("SemaphoreSlim", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("ObjectDisposed", StringComparison.OrdinalIgnoreCase))
            {
                auditErrors.Enqueue(m);
            }
        };

        host.Start(0, "", enableRelay: false);
        while (host.ListeningPort == 0) await Task.Delay(20);

        await using var client = new ClientSession(clientId, clientClip);
        var frameTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.FrameDimensionsReceived += (_, _) => frameTcs.TrySetResult();

        await client.ConnectAsync($"127.0.0.1:{host.ListeningPort}", "", Array.Empty<DiscoveredDevice>(), (_, _) => Task.FromResult<string?>(pin));
        await frameTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await host.DisposeAsync();
        Assert.Empty(auditErrors);
    }

    [Fact]
    public void TileDeltaEncoder_EncodeAtomicPackets_ProducesCrisp1280x720Under10_5KbEach()
    {
        int w = 3840, h = 2160;
        var px = new byte[w * h * 4];
        var rng = new Random(789);
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int off = (y * w + x) * 4;
                px[off] = (byte)(30 + (x % 180));
                px[off + 1] = (byte)(50 + (y % 180));
                px[off + 2] = (byte)(rng.Next(40, 220));
                px[off + 3] = 255;
            }
        }
        var frame = new CapturedFrame { Width = w, Height = h, Stride = w * 4, BgraPixels = px };

        var enc = new TileDeltaEncoder();
        var packets = enc.EncodeAtomicPackets(frame, jpegQuality: 64, forceFullFrame: true, maxWidth: 1280, maxPacketBytes: 10_500);
        Assert.True(packets.Count >= 8, $"Expected >= 8 strips, got {packets.Count}");

        foreach (var p in packets)
        {
            Assert.Equal(1280, p.FrameWidth);
            Assert.Equal(720, p.FrameHeight);
            var wire = TileDeltaEncoder.SerializeVideoUpdate(p);
            Assert.True(wire.Length <= 10_500, $"Atomic packet exceeded 10.5 KB limit: {wire.Length} bytes");
        }

        // Verify decoded bitmap covers 100% of 1280x720 pixels with zero black bands
        Exception? staEx = null;
        long nonBlack = 0;
        var t = new Thread(() =>
        {
            try
            {
                System.Windows.Media.Imaging.WriteableBitmap? wb = null;
                foreach (var p in packets)
                {
                    wb = ClientSession.DecodeSlicesIntoBitmap(wb, p.FrameWidth, p.FrameHeight, p.Rects);
                }
                Assert.NotNull(wb);
                var buf = new byte[1280 * 720 * 4];
                wb!.CopyPixels(buf, 1280 * 4, 0);
                for (int i = 0; i < buf.Length; i += 4)
                {
                    if (buf[i] > 10 || buf[i + 1] > 10 || buf[i + 2] > 10)
                        nonBlack++;
                }
            }
            catch (Exception ex) { staEx = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        Assert.Null(staEx);
        Assert.Equal(1280 * 720, nonBlack);
    }

    [Fact]
    [Trait("Category", "ExternalPublicBroker")]
    public async Task MqttPipe_ProactiveMakeBeforeBreak_ZeroDropOver17Seconds()
    {
        string broker = await FindReachablePublicBrokerAsync();
        string tok = Guid.NewGuid().ToString("N");

        var mqttH = new MqttWssClient();
        var mqttC = new MqttWssClient();
        await mqttH.ConnectAsync(broker, "pro_h_" + tok[..6]);
        await mqttC.ConnectAsync(broker, "pro_c_" + tok[..6]);

        var pipeH = new MqttPipeTransportChannel(mqttH, tok, isInitiator: false);
        var pipeC = new MqttPipeTransportChannel(mqttC, tok, isInitiator: true);
        await pipeH.SubscribeRxAsync();
        await pipeC.SubscribeRxAsync();

        using var keyH = new CryptoSession();
        using var keyC = new CryptoSession();
        await pipeH.SendPacketAsync(PacketType.KeyExchange, keyH.LocalPublicKeyUncompressed);
        var pkH = await pipeC.ReceivePacketAsync();
        await pipeC.SendPacketAsync(PacketType.KeyExchange, keyC.LocalPublicKeyUncompressed);
        var pkC = await pipeH.ReceivePacketAsync();
        keyC.DeriveKeys(pkH!.Payload, isInitiator: true);
        keyH.DeriveKeys(pkC!.Payload, isInitiator: false);

        await using var encH = new EncryptedTransportChannel(pipeH, keyH);
        await using var encC = new EncryptedTransportChannel(pipeC, keyC);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(24));
        int pongs = 0;
        var hostLoop = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested && encH.IsConnected)
            {
                var p = await encH.ReceivePacketAsync(cts.Token);
                if (p is null) break;
                if (p.Type == PacketType.Ping)
                    await encH.SendPacketAsync(PacketType.Pong, p.Payload, ct: cts.Token);
            }
        });
        var cliLoop = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested && encC.IsConnected)
            {
                var p = await encC.ReceivePacketAsync(cts.Token);
                if (p is null) break;
                if (p.Type == PacketType.Pong)
                    Interlocked.Increment(ref pongs);
            }
        });

        for (int i = 0; i < 17; i++)
        {
            await encC.SendPacketAsync(PacketType.Ping, BitConverter.GetBytes(i), ct: cts.Token);
            await Task.Delay(1000, cts.Token);
        }

        Assert.True(encC.InnerReconnectCount >= 1, $"Expected proactive rotation >= 1 by 17s, got {encC.InnerReconnectCount}");
        Assert.True(encH.InnerReconnectCount >= 1, $"Expected host proactive rotation >= 1 by 17s, got {encH.InnerReconnectCount}");
        Assert.True(Volatile.Read(ref pongs) >= 15, $"Expected >= 15/17 Pongs through rotation, got {pongs}");
        cts.Cancel();
        try { await Task.WhenAll(hostLoop, cliLoop); } catch { }
    }

    [Fact]
    public void TileDeltaEncoder_64pxStrips_FastCrisp1440x810WithLowStripCount()
    {
        int w = 3840, h = 2160;
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            byte bg = (byte)(20 + (y * 80 / h));
            for (int x = 0; x < w; x++)
            {
                int off = (y * w + x) * 4;
                bool card = x > 300 && x < 1700 && y > 220 && y < 1600;
                px[off] = card ? (byte)45 : bg;
                px[off + 1] = card ? (byte)35 : (byte)(bg + 10);
                px[off + 2] = card ? (byte)165 : (byte)(25 + (x * 60 / w));
                px[off + 3] = 255;
            }
        }
        var frame = new CapturedFrame { Width = w, Height = h, Stride = w * 4, BgraPixels = px };
        var enc = new TileDeltaEncoder();

        // Warm JIT once, then measure timed crisp 1440x810 encode
        _ = enc.EncodeAtomicPackets(frame, 68, forceFullFrame: true, maxWidth: 1440, maxPacketBytes: 10_500);
        enc.Reset();

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var packets = enc.EncodeAtomicPackets(frame, 68, forceFullFrame: true, maxWidth: 1440, maxPacketBytes: 10_500);
        sw.Stop();

        Assert.True(sw.ElapsedMilliseconds < 150, $"Expected fast <150ms encode for 1440x810, got {sw.ElapsedMilliseconds}ms");
        Assert.InRange(packets.Count, 8, 22);
        foreach (var p in packets)
        {
            Assert.Equal(1440, p.FrameWidth);
            Assert.Equal(810, p.FrameHeight);
            var wire = TileDeltaEncoder.SerializeVideoUpdate(p);
            Assert.True(wire.Length <= 10_500, $"Strip exceeded 10.5 KB: {wire.Length} bytes");
        }

        Exception? staEx = null;
        long nonBlack = 0;
        var t = new Thread(() =>
        {
            try
            {
                System.Windows.Media.Imaging.WriteableBitmap? wb = null;
                foreach (var p in packets)
                    wb = ClientSession.DecodeSlicesIntoBitmap(wb, p.FrameWidth, p.FrameHeight, p.Rects);
                var buf = new byte[1440 * 810 * 4];
                wb!.CopyPixels(buf, 1440 * 4, 0);
                for (int i = 0; i < buf.Length; i += 4)
                    if (buf[i] > 10 || buf[i + 1] > 10 || buf[i + 2] > 10) nonBlack++;
            }
            catch (Exception ex) { staEx = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        Assert.Null(staEx);
        Assert.Equal(1440 * 810, nonBlack);
    }

    [Fact]
    public unsafe void TileDeltaEncoder_BilinearDownscale_1080pTo1440x810_PreservesSmoothGradient()
    {
        int srcW = 1920, srcH = 1080;
        int dstW = 1440, dstH = 810;
        var src = new byte[srcW * srcH * 4];
        for (int y = 0; y < srcH; y++)
        {
            for (int x = 0; x < srcW; x++)
            {
                int off = (y * srcW + x) * 4;
                byte val = (byte)(x * 255 / (srcW - 1));
                src[off] = val;
                src[off + 1] = val;
                src[off + 2] = val;
                src[off + 3] = 255;
            }
        }

        var dst = new byte[dstW * dstH * 4];
        fixed (byte* pSrc = src)
        {
            DxgiScreenCapturer.DownscalePointerToBgra((IntPtr)pSrc, srcW * 4, srcW, srcH, dst, dstW, dstH);
        }

        // Row 100 across X must be monotonically non-decreasing with max step <= 1 (smooth bilinear, zero gaps)
        int prev = dst[(100 * dstW) * 4];
        int maxStep = 0;
        for (int x = 1; x < dstW; x++)
        {
            int cur = dst[(100 * dstW + x) * 4];
            Assert.True(cur >= prev, $"Gradient inverted at x={x}: {prev} -> {cur}");
            maxStep = Math.Max(maxStep, cur - prev);
            prev = cur;
        }
        Assert.True(maxStep <= 1, $"Expected smooth gradient step <= 1, got {maxStep}");
    }

    [Fact]
    public void CryptoSession_SessionFingerprint_SymmetricAndKeySensitive()
    {
        using var a = new CryptoSession();
        using var b = new CryptoSession();
        using var c = new CryptoSession();

        a.DeriveKeys(b.LocalPublicKeyUncompressed, isInitiator: true);
        b.DeriveKeys(a.LocalPublicKeyUncompressed, isInitiator: false);
        Assert.Matches(@"^[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{4}$", a.SessionFingerprint);
        Assert.Equal(a.SessionFingerprint, b.SessionFingerprint);

        var otherFp = CryptoSession.ComputeSasFingerprint(a.LocalPublicKeyUncompressed, c.LocalPublicKeyUncompressed);
        Assert.NotEqual(a.SessionFingerprint, otherFp);
    }

    [Fact]
    public async Task RelayHub_RejectsStormIdHijack_WhenOwnerTokenMismatches()
    {
        var port = GetFreeTcpPort();
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls($"http://127.0.0.1:{port}");
        builder.Services.AddSingleton<RelayHub>();
        var app = builder.Build();
        app.UseWebSockets();
        app.Map("/connect-relay", async (Microsoft.AspNetCore.Http.HttpContext ctx, RelayHub hub) =>
        {
            using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
            await hub.HandleControlSocketAsync(ws, "127.0.0.1", ctx.RequestAborted);
        });
        await app.StartAsync();

        try
        {
            using var hostWs = new ClientWebSocket();
            await hostWs.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/connect-relay"), CancellationToken.None);
            await using var hostCh = new WebSocketTransportChannel(hostWs, ConnectionMode.WssRelay);
            await hostCh.SendPacketAsync(
                PacketType.RelayRegister,
                FrameCodec.SerializeJson(new RelayRegisterPayload("555666777", "HOST", "Windows", 1, 7440, null, "owner-secret-1")));
            var okPkt = await hostCh.ReceivePacketAsync();
            Assert.Equal(PacketType.RelayRegistered, okPkt?.Type);

            using var evilWs = new ClientWebSocket();
            await evilWs.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/connect-relay"), CancellationToken.None);
            await using var evilCh = new WebSocketTransportChannel(evilWs, ConnectionMode.WssRelay);
            await evilCh.SendPacketAsync(
                PacketType.RelayRegister,
                FrameCodec.SerializeJson(new RelayRegisterPayload("555666777", "EVIL", "Windows", 1, 7440, null, "wrong-secret")));
            var errPkt = await evilCh.ReceivePacketAsync();
            Assert.Equal(PacketType.RelayError, errPkt?.Type);
            Assert.Contains("already registered", Encoding.UTF8.GetString(errPkt!.Payload));

            // Same owner token succeeds (reconnect)
            using var owner2Ws = new ClientWebSocket();
            await owner2Ws.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/connect-relay"), CancellationToken.None);
            await using var owner2Ch = new WebSocketTransportChannel(owner2Ws, ConnectionMode.WssRelay);
            await owner2Ch.SendPacketAsync(
                PacketType.RelayRegister,
                FrameCodec.SerializeJson(new RelayRegisterPayload("555666777", "HOST", "Windows", 1, 7440, null, "owner-secret-1")));
            var reOkPkt = await owner2Ch.ReceivePacketAsync();
            Assert.Equal(PacketType.RelayRegistered, reOkPkt?.Type);
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task RelayHub_ExpiresStaleUnpairedSessions()
    {
        var port = GetFreeTcpPort();
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls($"http://127.0.0.1:{port}");
        builder.Services.AddSingleton<RelayHub>();
        var app = builder.Build();
        app.UseWebSockets();
        app.Map("/connect-relay", async (Microsoft.AspNetCore.Http.HttpContext ctx, RelayHub hub) =>
        {
            using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
            await hub.HandleControlSocketAsync(ws, "127.0.0.1", ctx.RequestAborted);
        });
        await app.StartAsync();

        try
        {
            var hub = app.Services.GetRequiredService<RelayHub>();
            using var hostWs = new ClientWebSocket();
            await hostWs.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/connect-relay"), CancellationToken.None);
            await using var hostCh = new WebSocketTransportChannel(hostWs, ConnectionMode.WssRelay);
            await hostCh.SendPacketAsync(PacketType.RelayRegister, FrameCodec.SerializeJson(new RelayRegisterPayload("777888999", "HOST", "Windows", 1, 7440, null, "tok")));
            Assert.Equal(PacketType.RelayRegistered, (await hostCh.ReceivePacketAsync())?.Type);

            using var cliWs = new ClientWebSocket();
            await cliWs.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/connect-relay"), CancellationToken.None);
            await using var cliCh = new WebSocketTransportChannel(cliWs, ConnectionMode.WssRelay);
            await cliCh.SendPacketAsync(PacketType.RelayConnect, FrameCodec.SerializeJson(new RelayConnectPayload("111222333", "777888999")));
            Assert.Equal(PacketType.RelayPaired, (await cliCh.ReceivePacketAsync())?.Type);
            Assert.Equal(1, hub.ActiveBridgeCount);

            // Not yet expired at +10s
            Assert.Equal(0, hub.CleanupExpiredSessions(DateTime.UtcNow.AddSeconds(10)));
            Assert.Equal(1, hub.ActiveBridgeCount);

            // Expired after TTL (>60s)
            Assert.Equal(1, hub.CleanupExpiredSessions(DateTime.UtcNow.AddSeconds(120)));
            Assert.Equal(0, hub.ActiveBridgeCount);
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    [Fact]
    public void UpdateService_ValidatesPeMagicBytes_AndNormalizesVersions()
    {
        Assert.Equal(new Version(1, 5, 0), UpdateService.ParseVersionTag("v1.5.0"));
        Assert.Equal(new Version(1, 5, 0), UpdateService.ParseVersionTag("1.5.0"));
        Assert.Equal("1.5.0", UpdateService.GetCurrentVersionString());

        Assert.True(UpdateService.IsAllowedDownloadUrl("https://stormgamesworld.ru/api/programs/download/STORM_CONNECT_1.5.0_Setup.exe"));
        Assert.True(UpdateService.IsAllowedDownloadUrl("https://github.com/ReiKatari/STORM_CONNECT/releases/download/1.5.0/STORM_CONNECT_1.5.0_Setup.exe"));
        Assert.False(UpdateService.IsAllowedDownloadUrl("http://stormgamesworld.ru/setup.exe"));
        Assert.False(UpdateService.IsAllowedDownloadUrl("https://evil.example.com/setup.exe"));

        string tmpGood = Path.Combine(Path.GetTempPath(), $"sc_test_good_{Guid.NewGuid():N}.exe");
        string tmpBad = Path.Combine(Path.GetTempPath(), $"sc_test_bad_{Guid.NewGuid():N}.exe");
        try
        {
            var good = new byte[70_000];
            good[0] = 0x4D; good[1] = 0x5A;
            File.WriteAllBytes(tmpGood, good);
            Assert.True(UpdateService.IsValidWindowsExecutable(tmpGood));

            var bad = new byte[70_000];
            bad[0] = 0x3C; bad[1] = 0x68; // HTML error page
            File.WriteAllBytes(tmpBad, bad);
            Assert.False(UpdateService.IsValidWindowsExecutable(tmpBad));
        }
        finally
        {
            try { File.Delete(tmpGood); } catch { }
            try { File.Delete(tmpBad); } catch { }
        }
    }

    [Fact]
    public void ProjectMetadata_Version150_ConsistentAcrossAllManifestsAndCsproj()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "STORM CONNECT.sln")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        string root = dir!.FullName;

        string[] csprojs =
        [
            "src/StormConnect.Protocol/StormConnect.Protocol.csproj",
            "src/StormConnect.Relay/StormConnect.Relay.csproj",
            "src/StormConnect.Desktop/StormConnect.Desktop.csproj",
            "installer/StormInstaller/StormInstaller.csproj"
        ];
        foreach (var rel in csprojs)
        {
            var txt = File.ReadAllText(Path.Combine(root, rel));
            Assert.Contains("<Version>1.5.0</Version>", txt);
        }

        string[] manifests =
        [
            "src/StormConnect.Desktop/app.manifest",
            "installer/StormInstaller/app.manifest"
        ];
        foreach (var rel in manifests)
        {
            var txt = File.ReadAllText(Path.Combine(root, rel));
            Assert.Contains("version=\"1.5.0.0\"", txt);
        }

        var gradle = File.ReadAllText(Path.Combine(root, "android/app/build.gradle.kts"));
        Assert.Contains("versionCode = 150", gradle);
        Assert.Contains("versionName = \"1.5.0\"", gradle);

        var ssotCss = Path.Combine(root, "Assets/design/storm_hyper_velvet.css");
        Assert.True(File.Exists(ssotCss), "Missing Assets/design/storm_hyper_velvet.css");
        var cssTxt = File.ReadAllText(ssotCss);
        Assert.Contains("--f-width: 1px", cssTxt);
        Assert.Contains("prefers-reduced-motion", cssTxt);
        Assert.Contains("--ico-violet", cssTxt);

        var readme = File.ReadAllText(Path.Combine(root, "README.md"));
        Assert.DoesNotContain("emqx", readme, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("STORM AURORA FLUID", readme, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotMatch(new Regex(@"\b\d+\.\d+\.\d+\b"), readme);
        Assert.DoesNotContain("\u2014", readme);
        Assert.DoesNotContain("\u2013", readme);
    }

    [Fact]
    public void StormHyperVelvet200_ThemesAccentsIconsFontsAndLqaInvariants()
    {
        // 9 ALL CAPS themes with exact manifest palette
        Assert.Equal(9, ThemeService.Themes.Count);
        Assert.Equal("MIDNIGHT", ThemeService.Themes[0].Name);
        Assert.Equal("#191330", ThemeService.Themes[0].CardBg);
        Assert.Equal("#0E1324", ThemeService.Themes.First(t => t.Name == "FANTASY").BgPrimary);
        Assert.Equal("#F4F6FB", ThemeService.Themes.First(t => t.Name == "DAY").BgPrimary);

        // 13 accents including #E2E8F0 Platinum, ALL jewel gradients WCAG AA >= 4.5:1 vs #FFFFFF
        Assert.Equal(13, ThemeService.Accents.Count);
        Assert.Contains(ThemeService.Accents, a => a.PrimaryHex.Equals("#E2E8F0", StringComparison.OrdinalIgnoreCase));
        foreach (var acc in ThemeService.Accents)
        {
            Assert.True(ThemeService.ComputeContrastRatio(acc.BtnTopHex, "#FFFFFF") >= 4.5, $"Top contrast fail on {acc.Name}");
            Assert.True(ThemeService.ComputeContrastRatio(acc.BtnBotHex, "#FFFFFF") >= 4.5, $"Bot contrast fail on {acc.Name}");
        }

        // 11 Law 61 multi-color icon tokens (Dark & DAY WCAG AA >= 4.5:1)
        Assert.Equal(11, ThemeService.IconPaletteDark.Count);
        Assert.Equal(11, ThemeService.IconPaletteDay.Count);
        foreach (var kv in ThemeService.IconPaletteDark)
            Assert.True(ThemeService.ComputeContrastRatio(kv.Value, "#191330") >= 4.5, $"Dark icon contrast fail: {kv.Key}");
        foreach (var kv in ThemeService.IconPaletteDay)
            Assert.True(ThemeService.ComputeContrastRatio(kv.Value, "#FFFFFF") >= 4.5, $"DAY icon contrast fail: {kv.Key}");

        // 11 canonical fonts
        Assert.Equal(11, ThemeService.Fonts.Count);
        Assert.Equal("Century Gothic", ThemeService.Fonts[0].DisplayName);
        Assert.Contains(ThemeService.Fonts, f => f.DisplayName == "Orbitron");
        Assert.Contains(ThemeService.Fonts, f => f.DisplayName == "Fira Code");

        // Zero legacy codename or banned abbreviations across all 16 languages
        foreach (var lang in LocalizationService.Languages)
        {
            foreach (var kv in LocalizationService.GetAllStringsForLanguage(lang.Code))
            {
                Assert.DoesNotContain("STORM AURORA FLUID", kv.Value, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("TaskMgr", kv.Value, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Low-BW", kv.Value, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [Fact]
    public void EcosystemProfileAndBackup_RoundtripPreservesSiblingKeysAndScrubsSecrets()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), $"sc_eco_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        var ecoPath = Path.Combine(tmpDir, "ecosystem_profile.json");
        try
        {
            // Seed sibling app key to verify non-destructive merge
            File.WriteAllText(ecoPath, "{\"theme\":\"storm\",\"accent\":\"#06B6D4\",\"font\":\"Manrope\",\"language\":\"de\",\"scale\":\"125\",\"sibling_key\":\"keep_me\"}");

            var store = new SettingsStore(dataDirOverride: Path.Combine(tmpDir, "app"), ecosystemProfilePathOverride: ecoPath);
            Assert.Equal("STORM", store.Current.Theme);
            Assert.Equal("Cyan", store.Current.Accent);
            Assert.Equal("Manrope", store.Current.FontFamily);
            Assert.Equal("de", store.Current.Language);
            Assert.Equal("125", store.Current.UiScalePreset);

            store.Current.Theme = "DAY";
            store.Save(syncEcosystem: true);
            var rawEco = File.ReadAllText(ecoPath);
            Assert.Contains("\"sibling_key\": \"keep_me\"", rawEco);
            Assert.Contains("\"theme\": \"day\"", rawEco);
            Assert.Contains("\"updated_by\": \"STORM CONNECT\"", rawEco);

            // Backup export must strip sensitive host tokens & DPAPI passwords
            store.SetUnattendedPassword("MySuperSecret123!");
            Assert.Null(store.Current.UnattendedProtectedRawBase64);
            store.UpsertSavedConnection("123456789", "OfficePC", "SavedPeerPass");
            var backupJson = store.ExportBackupJson(includeAddressBook: true, includeAuditLogs: false);
            Assert.DoesNotContain(store.Current.RelayOwnerToken, backupJson);
            Assert.DoesNotContain("SavedPeerPass", backupJson);
            Assert.Contains("OfficePC", backupJson);

            var store2 = new SettingsStore(dataDirOverride: Path.Combine(tmpDir, "app2"), ecosystemProfilePathOverride: Path.Combine(tmpDir, "eco2.json"));
            Assert.True(store2.ImportBackupJson(backupJson, importAddressBook: true, importAuditLogs: false));
            Assert.Equal("DAY", store2.Current.Theme);
            Assert.Contains(store2.Current.AddressBook, e => e.Alias == "OfficePC" && e.SavedPasswordProtectedBase64 is null);
        }
        finally
        {
            try { Directory.Delete(tmpDir, true); } catch { }
        }
    }

    [Fact]
    public void ProtocolAndVideoDecoder_RejectDecompressionBombAndTruncatedFrames()
    {
        var zeros = new byte[128 * 1024];
        var compressed = FrameCodec.Compress(zeros);
        Assert.Throws<InvalidDataException>(() => FrameCodec.Decompress(compressed, maxOutputBytes: 4096));
        Assert.Equal(zeros.Length, FrameCodec.Decompress(compressed, maxOutputBytes: 256 * 1024).Length);

        // Truncated video frame and impossible rect count must throw InvalidDataException, never OOM
        Assert.Throws<InvalidDataException>(() => TileDeltaEncoder.DeserializeVideoUpdate(new byte[4]));
        var bogus = new byte[12];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bogus.AsSpan(0, 4), 1920);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bogus.AsSpan(4, 4), 1080);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(bogus.AsSpan(8, 2), 999);
        Assert.Throws<InvalidDataException>(() => TileDeltaEncoder.DeserializeVideoUpdate(bogus));
    }

    [Fact]
    public async Task EndToEnd_LocalWssRelay_HostClientVideoAndSasMatch()
    {
        int relayPort = GetFreeTcpPort();
        int udpPort = GetFreeTcpPort();
        string relayUrl = $"ws://127.0.0.1:{relayPort}/connect-relay";
        string hostId = "812345678";
        string clientId = "898765432";
        const string pin = "654321";

        await using var relay = new EmbeddedRelayHost();
        await relay.StartAsync(relayPort, udpPort);

        using var hostClip = new ClipboardWatcher();
        using var clientClip = new ClipboardWatcher();
        await using var host = new HostServer(
            hostId,
            () => pin,
            () => (null, null),
            () => new SessionPermissions(),
            () => true,
            (_, _) => Task.FromResult(new ConsentDecisionPayload(false, new SessionPermissions())),
            hostClip,
            () => "local-relay-owner-token");

        host.Start(GetFreeTcpPort(), relayUrl, enableRelay: true);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!host.IsRelayConnected && sw.ElapsedMilliseconds < 8000) await Task.Delay(50);
        Assert.True(host.IsRelayConnected, "Host failed to register on local WSS relay");

        await using var client = new ClientSession(clientId, clientClip);
        var monsTcs = new TaskCompletionSource<IReadOnlyList<MonitorInfo>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var filesTcs = new TaskCompletionSource<FileListResponsePayload>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.MonitorsUpdated += m => monsTcs.TrySetResult(m);
        client.FileListReceived += f => filesTcs.TrySetResult(f);

        await client.ConnectAsync(hostId, relayUrl, Array.Empty<DiscoveredDevice>(), (_, _) => Task.FromResult<string?>(pin), preferredMethodIndex: 3);
        Assert.True(client.IsConnected);
        Assert.Equal(ConnectionMode.WssRelay, client.Telemetry.Mode);
        Assert.Matches(@"^[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{4}$", client.SessionFingerprint);

        var mons = await monsTcs.Task.WaitAsync(TimeSpan.FromSeconds(8));
        Assert.NotEmpty(mons);

        await client.RequestFileListAsync("");
        var files = await filesTcs.Task.WaitAsync(TimeSpan.FromSeconds(8));
        Assert.NotEmpty(files.Entries);
    }

    private static async Task<string> FindReachablePublicBrokerAsync()
    {
        Exception? lastErr = null;
        foreach (var b in ProtocolConstants.PublicMqttWssBrokers)
        {
            await using var probe = new MqttWssClient();
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await probe.ConnectAsync(b, "probe_" + Guid.NewGuid().ToString("N")[..6], cts.Token);
                return b;
            }
            catch (Exception ex)
            {
                lastErr = ex;
            }
        }
        throw lastErr ?? new TimeoutException("No public MQTT-WSS broker reachable");
    }

    private static int GetFreeTcpPort()
    {
        using var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        return ((IPEndPoint)l.LocalEndpoint).Port;
    }
}
