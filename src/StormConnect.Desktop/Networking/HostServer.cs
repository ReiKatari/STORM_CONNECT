using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using StormConnect.Desktop.Engine;
using StormConnect.Protocol;

namespace StormConnect.Desktop.Networking;

public sealed record IncomingConsentRequest(
    string ClientStormId,
    string ClientName,
    string RemoteEndpoint,
    ConnectionMode Mode,
    SessionPermissions ProposedPermissions,
    string SessionFingerprint = ""
);

public sealed class HostSessionContext
{
    public required string SessionId { get; init; }
    public required string ClientName { get; init; }
    public required string ClientStormId { get; init; }
    public required ConnectionMode Mode { get; init; }
    public required SessionPermissions Permissions { get; set; }
    public DateTime ConnectedUtc { get; init; } = DateTime.UtcNow;
}

/// <summary>
/// Accepts incoming remote control sessions over Direct TCP (port 7440) and WSS Relay,
/// performs ECDH P-256 + AES-256-GCM handshake, authenticates PIN/unattended password,
/// requests explicit interactive Consent when needed, and streams monitors/input/clipboard/files/audio.
/// </summary>
public sealed class HostServer : IAsyncDisposable
{
    private readonly string _stormId;
    private readonly Func<string> _getPin;
    private readonly Func<(string? Hash, byte[]? Salt)> _getUnattendedCredentials;
    private readonly Func<SessionPermissions> _getDefaultPermissions;
    private readonly Func<bool> _getAllowIncoming;
    private readonly Func<IncomingConsentRequest, CancellationToken, Task<ConsentDecisionPayload>> _consentPrompt;
    private readonly ClipboardWatcher _clipboard;
    private readonly Func<string> _getRelayOwnerToken;
    private readonly string _fallbackRelayOwnerToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private CancellationTokenSource? _relayCts;
    private int _listenPort = ProtocolConstants.DefaultDirectPort;
    private string _relayUrl = ProtocolConstants.DefaultRelayUrl;
    private readonly ConcurrentDictionary<string, ITransportChannel> _activeClients = new();
    private readonly ConcurrentDictionary<string, HostSessionContext> _activeContexts = new();
    private readonly ConcurrentDictionary<string, Task> _activeSessionTasks = new();
    private readonly ConcurrentDictionary<string, DateTime> _seenMeshTokens = new();
    private readonly SemaphoreSlim _publicMeshGate = new(4, 4);
    private int _connectedBrokerCount;

    public bool IsRelayConnected { get; private set; }
    public int ConnectedBrokerCount => Volatile.Read(ref _connectedBrokerCount);
    public int ActiveClientCount => _activeClients.Count;
    public int ListeningPort { get; private set; }
    public string? ActiveRelayEndpoint { get; private set; }

    public event Action<bool>? RelayStatusChanged;
    public event Action<HostSessionContext>? ClientConnected;
    public event Action<string>? ClientDisconnected;
    public event Action<ChatMessagePayload>? ChatReceived;
    public event Action<string>? AuditLogEvent;

    public HostServer(
        string stormId,
        Func<string> getPin,
        Func<(string? Hash, byte[]? Salt)> getUnattendedCredentials,
        Func<SessionPermissions> getDefaultPermissions,
        Func<bool> getAllowIncoming,
        Func<IncomingConsentRequest, Task<ConsentDecisionPayload>> consentPrompt,
        ClipboardWatcher clipboard)
        : this(stormId, getPin, getUnattendedCredentials, getDefaultPermissions, getAllowIncoming,
            (req, _) => consentPrompt(req), clipboard)
    {
    }

    public HostServer(
        string stormId,
        Func<string> getPin,
        Func<(string? Hash, byte[]? Salt)> getUnattendedCredentials,
        Func<SessionPermissions> getDefaultPermissions,
        Func<bool> getAllowIncoming,
        Func<IncomingConsentRequest, CancellationToken, Task<ConsentDecisionPayload>> consentPrompt,
        ClipboardWatcher clipboard,
        Func<string>? getRelayOwnerToken = null)
    {
        _stormId = DeviceIdentity.NormalizeId(stormId);
        _getPin = getPin;
        _getUnattendedCredentials = getUnattendedCredentials;
        _getDefaultPermissions = getDefaultPermissions;
        _getAllowIncoming = getAllowIncoming;
        _consentPrompt = consentPrompt;
        _clipboard = clipboard;
        _getRelayOwnerToken = getRelayOwnerToken ?? (() => _fallbackRelayOwnerToken);

        _clipboard.LocalClipboardChanged += OnLocalClipboardChanged;
    }

    public void Start(int directPort, string relayUrl, bool enableRelay)
    {
        _listenPort = directPort;
        _relayUrl = relayUrl;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        Task.Run(() => AcceptTcpLoopAsync(ct), ct);
        if (enableRelay)
            StartRelayLoop(relayUrl);
    }

    public void UpdateRelay(string relayUrl, bool enableRelay)
    {
        _relayUrl = relayUrl;
        _relayCts?.Cancel();
        _relayCts?.Dispose();
        _relayCts = null;
        IsRelayConnected = false;
        ActiveRelayEndpoint = null;
        RelayStatusChanged?.Invoke(false);

        if (enableRelay && _cts is not null)
            StartRelayLoop(relayUrl);
    }

    private void StartRelayLoop(string relayUrl)
    {
        _relayCts = CancellationTokenSource.CreateLinkedTokenSource(_cts!.Token);
        var ct = _relayCts.Token;
        if (string.IsNullOrWhiteSpace(relayUrl))
        {
            foreach (var broker in ProtocolConstants.PublicMqttWssBrokers)
                Task.Run(() => PublicMqttMeshBrokerLoopAsync(broker, ct), ct);
        }
        else
        {
            Task.Run(() => RelayControlLoopAsync(relayUrl, ct), ct);
        }
    }

    private async Task PublicMqttMeshBrokerLoopAsync(string brokerUrl, CancellationToken ct)
    {
        int backoffMs = 1500;
        while (!ct.IsCancellationRequested)
        {
            bool countedOnline = false;
            await using var mqtt = new MqttWssClient();
            try
            {
                string cid = $"sc_h_{_stormId}_{Guid.NewGuid().ToString("N")[..6]}";
                await mqtt.ConnectAsync(brokerUrl, cid, ct).ConfigureAwait(false);
                await mqtt.SubscribeAsync($"sc/v1/s/{_stormId}", ct).ConfigureAwait(false);

                int nowOnline = Interlocked.Increment(ref _connectedBrokerCount);
                countedOnline = true;
                IsRelayConnected = nowOnline > 0;
                ActiveRelayEndpoint = $"{nowOnline}/{ProtocolConstants.PublicMqttWssBrokers.Length} WSS Mesh";
                RelayStatusChanged?.Invoke(true);
                backoffMs = 1500;

                while (mqtt.IsConnected && !ct.IsCancellationRequested)
                {
                    var msg = await mqtt.ReadMessageAsync(ct).ConfigureAwait(false);
                    if (msg is null) break;

                    try
                    {
                        using var doc = JsonDocument.Parse(msg.Value.Payload);
                        var token = doc.RootElement.TryGetProperty("Token", out var tp) ? tp.GetString() : null;
                        var fromId = doc.RootElement.TryGetProperty("FromStormId", out var fp) ? fp.GetString() : "Peer";
                        if (!string.IsNullOrWhiteSpace(token) && _seenMeshTokens.Count < 256 && _seenMeshTokens.TryAdd(token!, DateTime.UtcNow))
                        {
                            // Prune old tokens
                            foreach (var kv in _seenMeshTokens)
                                if ((DateTime.UtcNow - kv.Value).TotalMinutes > 3) _seenMeshTokens.TryRemove(kv.Key, out _);

                            _ = Task.Run(() => HandlePublicMeshSessionAsync(brokerUrl, token!, fromId ?? "Peer", ct), ct);
                        }
                    }
                    catch { }
                }
            }
            catch (OperationCanceledException) { break; }
            catch { }
            finally
            {
                if (countedOnline)
                {
                    int rem = Interlocked.Decrement(ref _connectedBrokerCount);
                    IsRelayConnected = rem > 0;
                    ActiveRelayEndpoint = rem > 0 ? $"{rem}/{ProtocolConstants.PublicMqttWssBrokers.Length} WSS Mesh" : null;
                    RelayStatusChanged?.Invoke(rem > 0);
                }
            }

            try
            {
                await Task.Delay(backoffMs, ct).ConfigureAwait(false);
                backoffMs = Math.Min(15_000, backoffMs * 2);
            }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task HandlePublicMeshSessionAsync(string brokerUrl, string token, string peerStormId, CancellationToken ct)
    {
        if (!await _publicMeshGate.WaitAsync(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false))
            return;
        try
        {
            var mqtt = new MqttWssClient();
            string cid = $"sc_hs_{_stormId}_{Guid.NewGuid().ToString("N")[..6]}";
            await mqtt.ConnectAsync(brokerUrl, cid, ct).ConfigureAwait(false);
            var pipe = new MqttPipeTransportChannel(mqtt, token, isInitiator: false);
            await pipe.SubscribeRxAsync(ct).ConfigureAwait(false);
            await Task.Delay(120, ct).ConfigureAwait(false);
            await HandleIncomingChannelAsync(pipe, $"Mesh:{peerStormId}", ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            AuditLogEvent?.Invoke($"Public mesh session error: {ex.Message}");
        }
        finally
        {
            try { _publicMeshGate.Release(); } catch { }
        }
    }

    private async Task AcceptTcpLoopAsync(CancellationToken ct)
    {
        try
        {
            try
            {
                _listener = TcpListener.Create(_listenPort);
            }
            catch
            {
                _listener = new TcpListener(IPAddress.Any, _listenPort);
            }
            _listener.Start();
            ListeningPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
            AuditLogEvent?.Invoke($"Direct TCP host listening on port {ListeningPort}");

            while (!ct.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                var remoteEp = client.Client.RemoteEndPoint?.ToString() ?? "LAN";
                var mode = IsPrivateIp(((IPEndPoint?)client.Client.RemoteEndPoint)?.Address)
                    ? ConnectionMode.LanDirect
                    : ConnectionMode.DirectIp;
                var channel = new TcpTransportChannel(client, mode);
                _ = Task.Run(() => HandleIncomingChannelAsync(channel, remoteEp, ct), ct);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            AuditLogEvent?.Invoke($"Direct TCP listener stopped: {ex.Message}");
        }
    }

    private async Task RelayControlLoopAsync(string relayUrl, CancellationToken ct)
    {
        int backoffMs = 1500;
        while (!ct.IsCancellationRequested)
        {
            ClientWebSocket? ws = null;
            try
            {
                ws = new ClientWebSocket();
                ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(15);
                await ws.ConnectAsync(new Uri(relayUrl), ct).ConfigureAwait(false);

                await using var ch = new WebSocketTransportChannel(ws, ConnectionMode.WssRelay);
                var reg = new RelayRegisterPayload(
                    _stormId,
                    Environment.MachineName,
                    "Windows",
                    DxgiScreenCapturer.GetMonitors().Count(m => m.Index >= 0),
                    _listenPort,
                    null,
                    _getRelayOwnerToken());
                await ch.SendPacketAsync(PacketType.RelayRegister, FrameCodec.SerializeJson(reg), ct: ct).ConfigureAwait(false);

                backoffMs = 1500;
                using var pingCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var pingTask = Task.Run(async () =>
                {
                    while (!pingCts.IsCancellationRequested)
                    {
                        await Task.Delay(15000, pingCts.Token).ConfigureAwait(false);
                        await ch.SendPacketAsync(PacketType.Ping, Array.Empty<byte>(), ct: pingCts.Token).ConfigureAwait(false);
                    }
                }, pingCts.Token);

                while (ch.IsConnected && !ct.IsCancellationRequested)
                {
                    var pkt = await ch.ReceivePacketAsync(ct).ConfigureAwait(false);
                    if (pkt is null) break;

                    if (pkt.Type == PacketType.RelayRegistered)
                    {
                        IsRelayConnected = true;
                        RelayStatusChanged?.Invoke(true);
                    }
                    else if (pkt.Type == PacketType.RelayPaired)
                    {
                        var paired = FrameCodec.DeserializeJson<RelayPairedPayload>(pkt.Payload);
                        if (paired is not null)
                            _ = Task.Run(() => ConnectRelaySessionPipeAsync(relayUrl, paired, ct), ct);
                    }
                    else if (pkt.Type == PacketType.RelayError)
                    {
                        var err = Encoding.UTF8.GetString(pkt.Payload);
                        AuditLogEvent?.Invoke($"Relay control error: {err}");
                        break;
                    }
                }
                pingCts.Cancel();
            }
            catch (OperationCanceledException) { break; }
            catch { }
            finally
            {
                IsRelayConnected = false;
                RelayStatusChanged?.Invoke(false);
                ws?.Dispose();
            }

            try
            {
                await Task.Delay(backoffMs, ct).ConfigureAwait(false);
                backoffMs = Math.Min(20_000, backoffMs * 2);
            }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task ConnectRelaySessionPipeAsync(string controlRelayUrl, RelayPairedPayload paired, CancellationToken ct)
    {
        try
        {
            var baseUri = new Uri(controlRelayUrl);
            var builder = new UriBuilder(baseUri)
            {
                Path = $"/session/{paired.SessionToken}",
                Query = "role=target"
            };
            var ws = new ClientWebSocket();
            ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(15);
            await ws.ConnectAsync(builder.Uri, ct).ConfigureAwait(false);
            var ch = new WebSocketTransportChannel(ws, ConnectionMode.WssRelay);
            await HandleIncomingChannelAsync(ch, $"Relay:{paired.PeerStormId}", ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            AuditLogEvent?.Invoke($"Relay session error: {ex.Message}");
        }
    }

    private async Task HandleIncomingChannelAsync(ITransportChannel rawChannel, string remoteEndpoint, CancellationToken ct)
    {
        var sessionId = Guid.NewGuid().ToString("N")[..12];
        ITransportChannel channel = rawChannel;
        CryptoSession? crypto = null;

        try
        {
            if (!_getAllowIncoming())
            {
                await rawChannel.SendPacketAsync(PacketType.Disconnect, Encoding.UTF8.GetBytes(Services.LocalizationService.T("StatusIncomingDisabled")), ct: ct);
                return;
            }

            // 1. KeyExchange (Host acts as responder: isInitiator = false)
            crypto = new CryptoSession();
            await rawChannel.SendPacketAsync(PacketType.KeyExchange, crypto.LocalPublicKeyUncompressed, ct: ct).ConfigureAwait(false);

            using var keyWaitCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            keyWaitCts.CancelAfter(TimeSpan.FromSeconds(12));
            var rxTask = rawChannel.ReceivePacketAsync(keyWaitCts.Token);

            // If over WssRelay and client hasn't replied after 1.5s (broker route warm-up), re-send Host KeyExchange once
            if (rawChannel.Mode == ConnectionMode.WssRelay && await Task.WhenAny(rxTask, Task.Delay(1500, keyWaitCts.Token)).ConfigureAwait(false) != rxTask)
            {
                await rawChannel.SendPacketAsync(PacketType.KeyExchange, crypto.LocalPublicKeyUncompressed, ct: keyWaitCts.Token).ConfigureAwait(false);
            }

            var peerKeyPkt = await rxTask.ConfigureAwait(false);
            if (peerKeyPkt is null || peerKeyPkt.Type != PacketType.KeyExchange)
                return;
            crypto.DeriveKeys(peerKeyPkt.Payload, isInitiator: false);
            var sessionFingerprint = crypto.SessionFingerprint;

            channel = new EncryptedTransportChannel(rawChannel, crypto);
            crypto = null; // Ownership transferred to EncryptedTransportChannel

            // 2. Send Hello + AuthChallenge
            var monitors = DxgiScreenCapturer.GetMonitors();
            var hello = new HelloPayload(_stormId, Environment.MachineName, "Windows", Services.UpdateService.GetCurrentVersionString(), monitors.Count(m => m.Index >= 0), true);
            await channel.SendPacketAsync(PacketType.Hello, FrameCodec.SerializeJson(hello), ct: ct).ConfigureAwait(false);

            var pinSalt = RandomNumberGenerator.GetBytes(16);
            var challengeNonce = RandomNumberGenerator.GetBytes(32);
            var (unattHash, unattSalt) = _getUnattendedCredentials();
            var challenge = new AuthChallengePayload(
                unattSalt ?? pinSalt,
                challengeNonce,
                AllowPinConsent: true,
                AllowUnattended: !string.IsNullOrWhiteSpace(unattHash) && unattSalt is not null);
            await channel.SendPacketAsync(PacketType.AuthRequest, FrameCodec.SerializeJson(challenge), ct: ct).ConfigureAwait(false);

            string? cachedPinValue = null;
            string? cachedPinHash = null;
            bool VerifySecretProof(string? proof)
            {
                if (string.IsNullOrWhiteSpace(proof)) return false;
                if (!string.IsNullOrWhiteSpace(unattHash) && CryptoSession.VerifyChallengeProof(unattHash, challengeNonce, proof))
                    return true;
                var curPin = _getPin();
                if (!string.Equals(curPin, cachedPinValue, StringComparison.Ordinal) || cachedPinHash is null)
                {
                    cachedPinValue = curPin;
                    cachedPinHash = CryptoSession.HashPassword(curPin, challenge.Salt);
                }
                return CryptoSession.VerifyChallengeProof(cachedPinHash, challengeNonce, proof);
            }

            // 3. Receive initial AuthRequest from Client
            var authPkt = await channel.ReceivePacketAsync(ct).ConfigureAwait(false);
            if (authPkt is null || authPkt.Type != PacketType.AuthRequest) return;
            var authReq = FrameCodec.DeserializeJson<AuthRequestPayload>(authPkt.Payload);
            if (authReq is null) return;

            var perms = _getDefaultPermissions().Clone();
            bool authorized = VerifySecretProof(authReq.PinOrPasswordProof);
            Task<SconPacket?>? pendingRxTask = null;

            if (!authorized)
            {
                // Notify client that manual approval or PIN/password is needed, and show Host Consent Modal simultaneously
                await channel.SendPacketAsync(
                    PacketType.AuthResponse,
                    FrameCodec.SerializeJson(new AuthResponsePayload(false, true, Services.LocalizationService.T("StatusWaitingConsent"), perms)),
                    ct: ct).ConfigureAwait(false);

                using var consentCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var consentTask = _consentPrompt(new IncomingConsentRequest(
                    authReq.ClientStormId,
                    authReq.ClientName,
                    remoteEndpoint,
                    channel.Mode,
                    perms,
                    sessionFingerprint), consentCts.Token);

                var authRxTask = channel.ReceivePacketAsync(ct);
                int failedAuthAttempts = 0;

                while (!authorized)
                {
                    var finished = await Task.WhenAny(consentTask, authRxTask).ConfigureAwait(false);
                    if (finished == consentTask)
                    {
                        var decision = await consentTask.ConfigureAwait(false);
                        if (!decision.Accepted)
                        {
                            await channel.SendPacketAsync(
                                PacketType.AuthResponse,
                                FrameCodec.SerializeJson(new AuthResponsePayload(false, false, Services.LocalizationService.T("StatusDeclinedByHost"), perms)),
                                ct: ct).ConfigureAwait(false);
                            return;
                        }
                        perms = decision.Permissions;
                        pendingRxTask = authRxTask; // preserve in-flight read without cancelling socket
                        authorized = true;
                        break;
                    }
                    else
                    {
                        var nextPkt = await authRxTask.ConfigureAwait(false);
                        if (nextPkt is null || nextPkt.Type == PacketType.Disconnect)
                        {
                            consentCts.Cancel();
                            return;
                        }
                        if (nextPkt.Type == PacketType.AuthRequest)
                        {
                            var retryReq = FrameCodec.DeserializeJson<AuthRequestPayload>(nextPkt.Payload);
                            if (retryReq is not null && VerifySecretProof(retryReq.PinOrPasswordProof))
                            {
                                consentCts.Cancel(); // closes Host Consent Modal automatically!
                                authorized = true;
                                break;
                            }
                            failedAuthAttempts++;
                            if (failedAuthAttempts >= 5)
                            {
                                consentCts.Cancel();
                                await channel.SendPacketAsync(
                                    PacketType.AuthResponse,
                                    FrameCodec.SerializeJson(new AuthResponsePayload(false, false, Services.LocalizationService.T("StatusWrongPinOrPwd"), perms)),
                                    ct: ct).ConfigureAwait(false);
                                return;
                            }
                            await Task.Delay(failedAuthAttempts * 350, ct).ConfigureAwait(false);
                            await channel.SendPacketAsync(
                                PacketType.AuthResponse,
                                FrameCodec.SerializeJson(new AuthResponsePayload(false, true, Services.LocalizationService.T("StatusWrongPinOrPwd"), perms)),
                                ct: ct).ConfigureAwait(false);
                        }
                        authRxTask = channel.ReceivePacketAsync(ct);
                    }
                }
            }

            await channel.SendPacketAsync(
                PacketType.AuthResponse,
                FrameCodec.SerializeJson(new AuthResponsePayload(true, false, Services.LocalizationService.T("StatusConnectedSimple"), perms)),
                ct: ct).ConfigureAwait(false);

            var ctx = new HostSessionContext
            {
                SessionId = sessionId,
                ClientName = authReq.ClientName,
                ClientStormId = authReq.ClientStormId,
                Mode = channel.Mode,
                Permissions = perms
            };
            _activeClients[sessionId] = channel;
            _activeContexts[sessionId] = ctx;
            ClientConnected?.Invoke(ctx);
            string routeInfo = (channel as EncryptedTransportChannel)?.InnerBrokerUrl is { Length: > 0 } burl
                ? $"{channel.Mode} ({burl})"
                : channel.Mode.ToString();
            Services.SessionLogger.Log("HOST", $"Session started ({sessionId}): {authReq.ClientName} ({authReq.ClientStormId}) via {routeInfo}");
            AuditLogEvent?.Invoke($"Session started: {authReq.ClientName} ({authReq.ClientStormId}) via {routeInfo}");

            await channel.SendPacketAsync(PacketType.MonitorList, FrameCodec.SerializeJson(monitors), ct: ct).ConfigureAwait(false);
            var loopTask = RunHostSessionLoopAsync(channel, ctx, pendingRxTask, ct);
            _activeSessionTasks[sessionId] = loopTask;
            await loopTask.ConfigureAwait(false);
            Services.SessionLogger.Log("HOST", $"Session closed ({sessionId}): {authReq.ClientName}");
        }
        catch (OperationCanceledException)
        {
            Services.SessionLogger.Log("HOST", $"Session cancelled ({sessionId})");
        }
        catch (Exception ex)
        {
            Services.SessionLogger.Log("HOST", $"Session ended ({sessionId}): {ex.Message}");
            AuditLogEvent?.Invoke($"Host session ended ({sessionId}): {ex.Message}");
        }
        finally
        {
            crypto?.Dispose();
            _activeSessionTasks.TryRemove(sessionId, out _);
            _activeClients.TryRemove(sessionId, out _);
            _activeContexts.TryRemove(sessionId, out _);
            ClientDisconnected?.Invoke(sessionId);
            await channel.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task RunHostSessionLoopAsync(ITransportChannel channel, HostSessionContext ctx, Task<SconPacket?>? pendingRxTask, CancellationToken parentCt)
    {
        using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(parentCt);
        var ct = sessionCts.Token;

        int activeMonitor = 0;
        int forceKeyFrame = 1;
        int framesSentCount = 0;
        long lastPeerRxTicks = DateTime.UtcNow.Ticks;
        int targetQuality = 75;
        using var capturer = new DxgiScreenCapturer();
        var encoder = new TileDeltaEncoder();
        using var audio = new AudioStreamer();

        void OnTransportReconnected(int count)
        {
            Services.SessionLogger.Log("HOST", $"Proactive/auto transport rotation (#{count}) for session {ctx.SessionId}");
        }

        if (channel is EncryptedTransportChannel encChannel)
            encChannel.InnerReconnected += OnTransportReconnected;

        audio.AudioFrameCaptured += async pcm =>
        {
            if (ctx.Permissions.AllowAudio && channel.IsConnected && !ct.IsCancellationRequested)
            {
                try { await channel.SendPacketAsync(PacketType.AudioFrame, pcm, compress: true, ct).ConfigureAwait(false); } catch { }
            }
        };

        // Do not auto-stream 25 pkt/s PCM audio over public WSS MQTT mesh unless client explicitly toggles Audio ON
        if (ctx.Permissions.AllowAudio && channel.Mode != ConnectionMode.WssRelay)
        {
            audio.StartCapture();
        }

        var activeUploads = new ConcurrentDictionary<string, (FileStream Stream, long TotalBytes, long Received, string Path, string ExpectedSha, IncrementalHash Hasher)>();

        // Pipelined bounded queue so frame N+1 captures/encodes concurrently while frame N transmits asynchronously
        var sendQueue = Channel.CreateBounded<(bool IsKey, List<(PacketType Type, byte[] Bytes)> Batch)>(new BoundedChannelOptions(2)
        {
            SingleReader = true,
            SingleWriter = true,
            FullMode = BoundedChannelFullMode.DropOldest
        });

        var sendTask = Task.Run(async () =>
        {
            try
            {
                await foreach (var item in sendQueue.Reader.ReadAllAsync(ct).ConfigureAwait(false))
                {
                    for (int i = 0; i < item.Batch.Count; i++)
                    {
                        if (ct.IsCancellationRequested || !channel.IsConnected) break;
                        var (pktType, pktBytes) = item.Batch[i];
                        await channel.SendPacketAsync(pktType, pktBytes, compress: false, ct).ConfigureAwait(false);
                        if (channel.Mode == ConnectionMode.WssRelay && item.Batch.Count > 4 && i + 1 < item.Batch.Count)
                        {
                            await Task.Delay(4, ct).ConfigureAwait(false);
                        }
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
            catch (Exception ex)
            {
                if (!ct.IsCancellationRequested && channel.IsConnected)
                {
                    Services.SessionLogger.Log("HOST", $"Video send error: {ex.Message}");
                    AuditLogEvent?.Invoke($"Video send error: {ex.Message}");
                }
            }
        }, ct);

        // Dedicated OS thread so SetThreadDesktop stays pinned to WinSta0\Default / UAC / Lock desktop
        var videoDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var captureThread = new Thread(() =>
        {
            int lastBytesSent = 0;
            try
            {
                while (!ct.IsCancellationRequested && channel.IsConnected)
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    try
                    {
                        int mon = Volatile.Read(ref activeMonitor);
                        bool key = Interlocked.Exchange(ref forceKeyFrame, 0) != 0;
                        int qSnapshot = Volatile.Read(ref targetQuality);
                        int maxWidth = 0;
                        int encodeQuality = qSnapshot;

                        if (channel.Mode == ConnectionMode.WssRelay)
                        {
                            if (qSnapshot >= 85)
                            {
                                maxWidth = 1920;
                                encodeQuality = 72;
                            }
                            else if (qSnapshot >= 65)
                            {
                                maxWidth = mon == -1 ? 1600 : 1440;
                                encodeQuality = 68;
                            }
                            else if (qSnapshot >= 45)
                            {
                                maxWidth = 1280;
                                encodeQuality = 58;
                            }
                            else
                            {
                                maxWidth = mon == -1 ? 1280 : 960;
                                encodeQuality = 46;
                            }
                        }

                        var frame = capturer.Capture(mon, maxWidth);
                        if (frame is not null)
                        {
                            if (channel.Mode == ConnectionMode.WssRelay)
                            {
                                var atomicPackets = encoder.EncodeAtomicPackets(frame, encodeQuality, key, maxWidth, maxPacketBytes: 10_500);
                                if (atomicPackets.Count > 0)
                                {
                                    int totalBytes = 0;
                                    var batch = new List<(PacketType Type, byte[] Bytes)>(atomicPackets.Count);
                                    for (int i = 0; i < atomicPackets.Count; i++)
                                    {
                                        var bytes = TileDeltaEncoder.SerializeVideoUpdate(atomicPackets[i]);
                                        totalBytes += bytes.Length;
                                        batch.Add((PacketType.VideoFrameTiles, bytes));
                                    }
                                    lastBytesSent = totalBytes;

                                    if (key)
                                        sendQueue.Writer.WriteAsync((true, batch), ct).AsTask().GetAwaiter().GetResult();
                                    else
                                        sendQueue.Writer.TryWrite((false, batch));

                                    framesSentCount++;
                                    if (framesSentCount <= 3 || key)
                                    {
                                        Services.SessionLogger.Log("HOST", $"Sent atomic frame #{framesSentCount}: strips={atomicPackets.Count} {atomicPackets[0].FrameWidth}x{atomicPackets[0].FrameHeight} totalBytes={totalBytes}");
                                    }
                                }
                            }
                            else
                            {
                                var update = encoder.Encode(frame, encodeQuality, key, maxWidth);
                                if (update is not null)
                                {
                                    var bytes = TileDeltaEncoder.SerializeVideoUpdate(update);
                                    lastBytesSent = bytes.Length;
                                    var pktType = update.IsFullFrame ? PacketType.VideoFrameFull : PacketType.VideoFrameTiles;
                                    var batch = new List<(PacketType Type, byte[] Bytes)>(1) { (pktType, bytes) };

                                    if (key || update.IsFullFrame)
                                        sendQueue.Writer.WriteAsync((true, batch), ct).AsTask().GetAwaiter().GetResult();
                                    else
                                        sendQueue.Writer.TryWrite((false, batch));

                                    framesSentCount++;
                                    if (framesSentCount <= 3)
                                    {
                                        Services.SessionLogger.Log("HOST", $"Sent video frame #{framesSentCount}: full={update.IsFullFrame} {update.FrameWidth}x{update.FrameHeight} bytes={bytes.Length}");
                                    }
                                }
                            }
                        }
                        else
                        {
                            Services.SessionLogger.Log("HOST", $"Capture returned null for monitor {mon}");
                        }
                    }
                    catch (OperationCanceledException) { break; }
                    catch (ObjectDisposedException) { break; }
                    catch (Exception ex)
                    {
                        if (ct.IsCancellationRequested || !channel.IsConnected) break;
                        Services.SessionLogger.Log("HOST", $"Video loop error: {ex.Message}");
                        AuditLogEvent?.Invoke($"Video send loop error: {ex.Message}");
                    }

                    int elapsed = (int)sw.ElapsedMilliseconds;
                    int targetInterval = channel.Mode == ConnectionMode.WssRelay
                        ? Math.Clamp(lastBytesSent / 700, 22, 80)
                        : 16;
                    lastBytesSent = 0;
                    if (elapsed < targetInterval)
                    {
                        if (ct.WaitHandle.WaitOne(targetInterval - elapsed)) break;
                    }
                }
            }
            finally
            {
                sendQueue.Writer.TryComplete();
                videoDone.TrySetResult();
            }
        })
        {
            IsBackground = true,
            Name = "StormCapture"
        };
        captureThread.Start();
        var videoTask = videoDone.Task;

        // Peer inactivity watchdog so dead remote clients never leave zombie capture sessions
        var watchdogTask = Task.Run(async () =>
        {
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    await Task.Delay(5000, ct).ConfigureAwait(false);
                    long idleTicks = DateTime.UtcNow.Ticks - Volatile.Read(ref lastPeerRxTicks);
                    if (idleTicks > TimeSpan.FromSeconds(35).Ticks)
                    {
                        Services.SessionLogger.Log("HOST", $"Peer heartbeat timeout (35s) on session {ctx.SessionId}");
                        sessionCts.Cancel();
                        break;
                    }
                }
            }
            catch (OperationCanceledException) { }
        }, ct);

        try
        {
            while (!ct.IsCancellationRequested && channel.IsConnected)
            {
                SconPacket? pkt;
                if (pendingRxTask is not null)
                {
                    pkt = await pendingRxTask.ConfigureAwait(false);
                    pendingRxTask = null;
                }
                else
                {
                    pkt = await channel.ReceivePacketAsync(ct).ConfigureAwait(false);
                }
                if (pkt is null || pkt.Type == PacketType.Disconnect) break;
                Volatile.Write(ref lastPeerRxTicks, DateTime.UtcNow.Ticks);

                switch (pkt.Type)
                {
                    case PacketType.MonitorSelect:
                        if (pkt.Payload.Length >= 4)
                        {
                            int mon = BitConverter.ToInt32(pkt.Payload, 0);
                            Interlocked.Exchange(ref activeMonitor, mon);
                            if (pkt.Payload.Length >= 8)
                            {
                                int reqQ = BitConverter.ToInt32(pkt.Payload, 4);
                                Interlocked.Exchange(ref targetQuality, Math.Clamp(reqQ, 25, 95));
                            }
                            encoder.Reset();
                            Interlocked.Exchange(ref forceKeyFrame, 1);
                        }
                        break;

                    case PacketType.InputMouse:
                        if (ctx.Permissions.AllowControl && pkt.Payload.Length >= 20)
                        {
                            double nx = BitConverter.ToDouble(pkt.Payload, 0);
                            double ny = BitConverter.ToDouble(pkt.Payload, 8);
                            byte btn = pkt.Payload[16];
                            byte act = pkt.Payload[17];
                            short wheel = BitConverter.ToInt16(pkt.Payload, 18);
                            NativeInputInjector.InjectMouse(new MouseEventData(nx, ny, btn, act, wheel), Volatile.Read(ref activeMonitor));
                        }
                        break;

                    case PacketType.InputKeyboard:
                        if (ctx.Permissions.AllowControl && pkt.Payload.Length >= 8)
                        {
                            ushort vk = BitConverter.ToUInt16(pkt.Payload, 0);
                            ushort scan = BitConverter.ToUInt16(pkt.Payload, 2);
                            bool isUp = pkt.Payload[4] != 0;
                            bool isExt = pkt.Payload[5] != 0;
                            ushort uChar = BitConverter.ToUInt16(pkt.Payload, 6);
                            NativeInputInjector.InjectKey(new KeyEventData(vk, scan, isUp, isExt, uChar == 0 ? null : (char)uChar));
                        }
                        break;

                    case PacketType.SessionAction:
                        if (pkt.Payload.Length >= 1)
                        {
                            var action = (SystemActionKind)pkt.Payload[0];
                            if (action == SystemActionKind.RequestKeyFrame)
                            {
                                encoder.Reset();
                                Interlocked.Exchange(ref forceKeyFrame, 1);
                                Services.SessionLogger.Log("HOST", $"Client requested crisp keyframe on session {ctx.SessionId}");
                            }
                            else if (action == SystemActionKind.EnableAudio && ctx.Permissions.AllowAudio)
                            {
                                audio.StartCapture();
                            }
                            else if (action == SystemActionKind.DisableAudio)
                            {
                                audio.StopCapture();
                            }
                            else if (action is SystemActionKind.MoveWindowNextMonitor or SystemActionKind.MoveWindowPrevMonitor && ctx.Permissions.AllowControl)
                            {
                                NativeInputInjector.ExecuteSystemAction(action);
                            }
                            else if (ctx.Permissions.AllowSystemActions)
                            {
                                NativeInputInjector.ExecuteSystemAction(action);
                            }
                        }
                        break;

                    case PacketType.ClipboardData:
                        if (ctx.Permissions.AllowClipboard)
                        {
                            var cb = FrameCodec.DeserializeJson<ClipboardPayload>(pkt.Payload);
                            if (cb is not null) _clipboard.ApplyRemoteClipboard(cb);
                        }
                        break;

                    case PacketType.FileListReq:
                        if (ctx.Permissions.AllowFileTransfer)
                        {
                            var reqPath = Encoding.UTF8.GetString(pkt.Payload);
                            var list = FileSystemHandler.ListDirectory(reqPath);
                            await channel.SendPacketAsync(PacketType.FileListResp, FrameCodec.SerializeJson(list), compress: true, ct).ConfigureAwait(false);
                        }
                        break;

                    case PacketType.FileOperationReq:
                        if (ctx.Permissions.AllowFileTransfer)
                        {
                            var op = FrameCodec.DeserializeJson<FileOperationRequestPayload>(pkt.Payload);
                            if (op is not null)
                            {
                                var res = FileSystemHandler.ExecuteOperation(op);
                                await channel.SendPacketAsync(PacketType.FileOperationResp, FrameCodec.SerializeJson(res), ct: ct).ConfigureAwait(false);
                            }
                        }
                        break;

                    case PacketType.FileTransferInit:
                        if (ctx.Permissions.AllowFileTransfer)
                        {
                            var init = FrameCodec.DeserializeJson<FileTransferInitPayload>(pkt.Payload);
                            if (init is not null)
                            {
                                if (init.IsUploadToRemote)
                                {
                                    var targetPath = Path.GetFullPath(init.RemotePath);
                                    var parentDir = Path.GetDirectoryName(targetPath);
                                    if (!string.IsNullOrWhiteSpace(parentDir))
                                        Directory.CreateDirectory(parentDir);
                                    var fs = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None);
                                    var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                                    var tidKey = init.TransferId.Trim();
                                    activeUploads[tidKey] = (fs, init.TotalBytes, 0, targetPath, init.Sha256Hex, hasher);
                                    if (init.TotalBytes == 0)
                                    {
                                        await fs.DisposeAsync().ConfigureAwait(false);
                                        var zeroSha = Convert.ToHexString(hasher.GetHashAndReset());
                                        hasher.Dispose();
                                        activeUploads.TryRemove(tidKey, out _);
                                        bool shaOk = string.IsNullOrWhiteSpace(init.Sha256Hex) || string.Equals(zeroSha, init.Sha256Hex, StringComparison.OrdinalIgnoreCase);
                                        if (!shaOk) { try { File.Delete(targetPath); } catch { } }
                                        var ack = new FileTransferAckPayload(tidKey, shaOk, 0, shaOk ? "Uploaded" : "SHA-256 mismatch");
                                        await channel.SendPacketAsync(PacketType.FileTransferAck, FrameCodec.SerializeJson(ack), ct: ct).ConfigureAwait(false);
                                    }
                                }
                                else
                                {
                                    _ = Task.Run(() => StreamFileToClientAsync(channel, init, ct), ct);
                                }
                            }
                        }
                        break;

                    case PacketType.FileTransferChunk:
                        if (ctx.Permissions.AllowFileTransfer && pkt.Payload.Length >= 36)
                        {
                            var tid = Encoding.ASCII.GetString(pkt.Payload, 0, 32).Trim();
                            int dataLen = BitConverter.ToInt32(pkt.Payload, 32);
                            if (dataLen < 0 || 36 + dataLen > pkt.Payload.Length)
                                break;
                            if (activeUploads.TryGetValue(tid, out var st))
                            {
                                await st.Stream.WriteAsync(pkt.Payload.AsMemory(36, dataLen), ct).ConfigureAwait(false);
                                st.Hasher.AppendData(pkt.Payload, 36, dataLen);
                                long rec = st.Received + dataLen;
                                activeUploads[tid] = (st.Stream, st.TotalBytes, rec, st.Path, st.ExpectedSha, st.Hasher);
                                if (rec >= st.TotalBytes)
                                {
                                    await st.Stream.DisposeAsync().ConfigureAwait(false);
                                    var actualSha = Convert.ToHexString(st.Hasher.GetHashAndReset());
                                    st.Hasher.Dispose();
                                    activeUploads.TryRemove(tid, out _);
                                    bool shaOk = string.IsNullOrWhiteSpace(st.ExpectedSha) || string.Equals(actualSha, st.ExpectedSha, StringComparison.OrdinalIgnoreCase);
                                    if (!shaOk) { try { File.Delete(st.Path); } catch { } }
                                    var ack = new FileTransferAckPayload(tid, shaOk, rec, shaOk ? "Uploaded" : "SHA-256 integrity mismatch");
                                    await channel.SendPacketAsync(PacketType.FileTransferAck, FrameCodec.SerializeJson(ack), ct: ct).ConfigureAwait(false);
                                }
                            }
                        }
                        break;

                    case PacketType.ChatMessage:
                        var chat = FrameCodec.DeserializeJson<ChatMessagePayload>(pkt.Payload);
                        if (chat is not null) ChatReceived?.Invoke(chat);
                        break;

                    case PacketType.Ping:
                        await channel.SendPacketAsync(PacketType.Pong, pkt.Payload, ct: ct).ConfigureAwait(false);
                        break;
                }
            }
        }
        finally
        {
            if (channel is EncryptedTransportChannel encCh)
                encCh.InnerReconnected -= OnTransportReconnected;
            sendQueue.Writer.TryComplete();
            sessionCts.Cancel();
            foreach (var up in activeUploads.Values)
            {
                try { await up.Stream.DisposeAsync(); } catch { }
                try { up.Hasher.Dispose(); } catch { }
            }
            try { await videoTask; } catch { }
            try { await sendTask; } catch { }
            try { await watchdogTask; } catch { }
        }
    }

    private static async Task StreamFileToClientAsync(ITransportChannel channel, FileTransferInitPayload init, CancellationToken ct)
    {
        try
        {
            if (!File.Exists(init.RemotePath))
            {
                await channel.SendPacketAsync(PacketType.FileTransferAck,
                    FrameCodec.SerializeJson(new FileTransferAckPayload(init.TransferId, false, 0, "File not found")), ct: ct);
                return;
            }

            var fi = new FileInfo(init.RemotePath);
            string shaHex;
            await using (var hashFs = File.OpenRead(init.RemotePath))
                shaHex = Convert.ToHexString(await SHA256.HashDataAsync(hashFs, ct).ConfigureAwait(false));

            var respInit = init with { TotalBytes = fi.Length, Sha256Hex = shaHex };
            await channel.SendPacketAsync(PacketType.FileTransferInit, FrameCodec.SerializeJson(respInit), ct: ct).ConfigureAwait(false);

            var tidBytes = Encoding.ASCII.GetBytes(init.TransferId.PadRight(32)[..32]);
            var buffer = new byte[ProtocolConstants.FileChunkBytes + 36];
            Buffer.BlockCopy(tidBytes, 0, buffer, 0, 32);

            await using var fs = new FileStream(init.RemotePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            int read;
            while ((read = await fs.ReadAsync(buffer.AsMemory(36, ProtocolConstants.FileChunkBytes), ct).ConfigureAwait(false)) > 0)
            {
                BitConverter.TryWriteBytes(buffer.AsSpan(32, 4), read);
                await channel.SendPacketAsync(PacketType.FileTransferChunk, buffer.AsMemory(0, 36 + read), compress: false, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            try
            {
                await channel.SendPacketAsync(PacketType.FileTransferAck,
                    FrameCodec.SerializeJson(new FileTransferAckPayload(init.TransferId, false, 0, ex.Message)), ct: ct);
            }
            catch { }
        }
    }

    private void OnLocalClipboardChanged(ClipboardPayload payload)
    {
        var json = FrameCodec.SerializeJson(payload);
        foreach (var kv in _activeClients)
        {
            if (_activeContexts.TryGetValue(kv.Key, out var ctx) && ctx.Permissions.AllowClipboard)
            {
                _ = Task.Run(async () =>
                {
                    try { await kv.Value.SendPacketAsync(PacketType.ClipboardData, json, compress: true).ConfigureAwait(false); } catch { }
                });
            }
        }
    }

    public async Task SendChatAsync(string text)
    {
        var msg = new ChatMessagePayload(Environment.MachineName, text, DateTime.UtcNow);
        var json = FrameCodec.SerializeJson(msg);
        foreach (var ch in _activeClients.Values)
        {
            try { await ch.SendPacketAsync(PacketType.ChatMessage, json).ConfigureAwait(false); } catch { }
        }
    }

    public async Task DisconnectClientAsync(string sessionId)
    {
        if (_activeClients.TryRemove(sessionId, out var ch))
        {
            try { await ch.SendPacketAsync(PacketType.Disconnect, Array.Empty<byte>()).ConfigureAwait(false); } catch { }
            await ch.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static bool IsPrivateIp(IPAddress? ip)
    {
        if (ip is null) return false;
        if (IPAddress.IsLoopback(ip)) return true;
        var b = ip.GetAddressBytes();
        if (b.Length != 4) return false;
        return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168);
    }

    public async ValueTask DisposeAsync()
    {
        _clipboard.LocalClipboardChanged -= OnLocalClipboardChanged;
        _relayCts?.Cancel();
        _cts?.Cancel();
        try { _listener?.Stop(); } catch { }
        var runningTasks = _activeSessionTasks.Values.ToArray();
        if (runningTasks.Length > 0)
        {
            try { await Task.WhenAny(Task.WhenAll(runningTasks), Task.Delay(1500)).ConfigureAwait(false); } catch { }
        }
        foreach (var ch in _activeClients.Values)
            await ch.DisposeAsync().ConfigureAwait(false);
        _activeClients.Clear();
        try { _relayCts?.Dispose(); } catch { }
        try { _cts?.Dispose(); } catch { }
        try { _publicMeshGate.Dispose(); } catch { }
    }
}
