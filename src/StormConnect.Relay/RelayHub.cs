using System.Buffers;
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using StormConnect.Protocol;

namespace StormConnect.Relay;

public sealed class RelayPeerEntry
{
    public required string StormId { get; init; }
    public required WebSocketTransportChannel Channel { get; init; }
    public string? OwnerToken { get; init; }
    public string HostName { get; set; } = string.Empty;
    public string OsName { get; set; } = string.Empty;
    public int MonitorCount { get; set; } = 1;
    public int DirectPort { get; set; } = ProtocolConstants.DefaultDirectPort;
    public string PublicUdpEndpoint { get; set; } = string.Empty;
    public DateTime LastSeenUtc { get; set; } = DateTime.UtcNow;
}

public sealed class RelayBridgeSession
{
    public required string Token { get; init; }
    public required string HostStormId { get; init; }
    public required string ClientStormId { get; init; }
    public WebSocket? InitiatorSocket { get; set; }
    public WebSocket? TargetSocket { get; set; }
    public bool InitiatorAttached { get; set; }
    public bool TargetAttached { get; set; }
    public TaskCompletionSource BothConnected { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public CancellationTokenSource SessionCts { get; } = new();
    public DateTime CreatedUtc { get; init; } = DateTime.UtcNow;
}

public sealed class RelayHub : IDisposable
{
    private static readonly TimeSpan UnpairedSessionTtl = TimeSpan.FromSeconds(60);
    private const int MaxActiveSessions = 2048;
    private const int MaxConnectPerIpPerMinute = 30;
    private const int MaxPendingSessionsPerTarget = 6;

    private readonly ConcurrentDictionary<string, RelayPeerEntry> _peers = new();
    private readonly ConcurrentDictionary<string, RelayBridgeSession> _sessions = new();
    private readonly ConcurrentDictionary<string, Queue<DateTime>> _connectRateByIp = new();
    private readonly Timer _cleanupTimer;
    private long _totalRelayedBytes;

    public RelayHub()
    {
        _cleanupTimer = new Timer(_ => CleanupExpiredSessions(), null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
    }

    public int ActivePeerCount => _peers.Count;
    public int ActiveBridgeCount => _sessions.Count;
    public long TotalRelayedBytes => Interlocked.Read(ref _totalRelayedBytes);

    public int CleanupExpiredSessions(DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        int removed = 0;
        foreach (var kv in _sessions)
        {
            var s = kv.Value;
            if (!s.BothConnected.Task.IsCompleted && (now - s.CreatedUtc) > UnpairedSessionTtl)
            {
                if (_sessions.TryRemove(kv.Key, out var removedSession))
                {
                    removed++;
                    try { removedSession.SessionCts.Cancel(); } catch { }
                    TryCloseSocket(removedSession.InitiatorSocket, "session_expired");
                    TryCloseSocket(removedSession.TargetSocket, "session_expired");
                }
            }
        }
        return removed;
    }

    private bool CheckConnectRateLimit(string remoteIp, string targetId)
    {
        if (_sessions.Count >= MaxActiveSessions) return false;
        int pendingForTarget = 0;
        foreach (var s in _sessions.Values)
            if (s.HostStormId == targetId && !s.BothConnected.Task.IsCompleted)
                pendingForTarget++;
        if (pendingForTarget >= MaxPendingSessionsPerTarget) return false;

        var key = string.IsNullOrWhiteSpace(remoteIp) ? "unknown" : remoteIp;
        var q = _connectRateByIp.GetOrAdd(key, _ => new Queue<DateTime>());
        var now = DateTime.UtcNow;
        lock (q)
        {
            while (q.Count > 0 && (now - q.Peek()).TotalSeconds > 60) q.Dequeue();
            if (q.Count >= MaxConnectPerIpPerMinute) return false;
            q.Enqueue(now);
        }
        return true;
    }

    public void Dispose()
    {
        try { _cleanupTimer.Dispose(); } catch { }
    }

    public async Task HandleControlSocketAsync(WebSocket ws, string remoteIp, CancellationToken ct)
    {
        await using var channel = new WebSocketTransportChannel(ws, ConnectionMode.WssRelay);
        string? registeredId = null;

        try
        {
            while (channel.IsConnected && !ct.IsCancellationRequested)
            {
                var pkt = await channel.ReceivePacketAsync(ct).ConfigureAwait(false);
                if (pkt is null) break;

                switch (pkt.Type)
                {
                    case PacketType.RelayRegister:
                    {
                        CleanupExpiredSessions();
                        var req = FrameCodec.DeserializeJson<RelayRegisterPayload>(pkt.Payload);
                        if (req is null) break;
                        var id = DeviceIdentity.NormalizeId(req.StormId);
                        if (id.Length != 9)
                        {
                            await channel.SendPacketAsync(PacketType.RelayError, Encoding.UTF8.GetBytes("Invalid STORM ID"), ct: ct);
                            break;
                        }

                        if (_peers.TryGetValue(id, out var existing) &&
                            !ReferenceEquals(existing.Channel, channel) &&
                            existing.Channel.IsConnected)
                        {
                            bool tokenOk = !string.IsNullOrEmpty(existing.OwnerToken) &&
                                           !string.IsNullOrEmpty(req.OwnerToken) &&
                                           TokensEqual(existing.OwnerToken, req.OwnerToken);
                            if (!tokenOk)
                            {
                                await channel.SendPacketAsync(
                                    PacketType.RelayError,
                                    Encoding.UTF8.GetBytes("STORM ID is already registered by another host"),
                                    ct: ct);
                                break;
                            }
                        }

                        registeredId = id;
                        var entry = new RelayPeerEntry
                        {
                            StormId = id,
                            Channel = channel,
                            OwnerToken = string.IsNullOrWhiteSpace(req.OwnerToken) ? null : req.OwnerToken.Trim(),
                            HostName = req.HostName,
                            OsName = req.OsName,
                            MonitorCount = req.MonitorCount,
                            DirectPort = req.DirectPort,
                            PublicUdpEndpoint = !string.IsNullOrWhiteSpace(req.PublicUdpEndpoint) ? req.PublicUdpEndpoint : remoteIp,
                            LastSeenUtc = DateTime.UtcNow
                        };
                        _peers[id] = entry;
                        await channel.SendPacketAsync(PacketType.RelayRegistered, Encoding.UTF8.GetBytes(id), ct: ct);
                        break;
                    }

                    case PacketType.RelayConnect:
                    {
                        CleanupExpiredSessions();
                        var req = FrameCodec.DeserializeJson<RelayConnectPayload>(pkt.Payload);
                        if (req is null) break;
                        var fromId = DeviceIdentity.NormalizeId(req.FromStormId);
                        var targetId = DeviceIdentity.NormalizeId(req.TargetStormId);

                        if (!_peers.TryGetValue(targetId, out var targetPeer) || !targetPeer.Channel.IsConnected)
                        {
                            await channel.SendPacketAsync(PacketType.RelayError, Encoding.UTF8.GetBytes($"Peer {targetId} is offline"), ct: ct);
                            break;
                        }
                        if (!CheckConnectRateLimit(remoteIp, targetId))
                        {
                            await channel.SendPacketAsync(PacketType.RelayError, Encoding.UTF8.GetBytes("Rate limit exceeded, retry shortly"), ct: ct);
                            break;
                        }

                        var token = Guid.NewGuid().ToString("N");
                        var session = new RelayBridgeSession
                        {
                            Token = token,
                            HostStormId = targetId,
                            ClientStormId = fromId
                        };
                        _sessions[token] = session;

                        var fromPeerUdp = _peers.TryGetValue(fromId, out var fp) ? fp.PublicUdpEndpoint : remoteIp;
                        var toInitiator = new RelayPairedPayload(token, targetId, targetPeer.PublicUdpEndpoint, IsInitiator: true);
                        var toTarget = new RelayPairedPayload(token, fromId, fromPeerUdp, IsInitiator: false);

                        await channel.SendPacketAsync(PacketType.RelayPaired, FrameCodec.SerializeJson(toInitiator), ct: ct);
                        await targetPeer.Channel.SendPacketAsync(PacketType.RelayPaired, FrameCodec.SerializeJson(toTarget), ct: ct);
                        break;
                    }

                    case PacketType.Ping:
                    {
                        CleanupExpiredSessions();
                        if (registeredId is not null && _peers.TryGetValue(registeredId, out var p))
                            p.LastSeenUtc = DateTime.UtcNow;
                        await channel.SendPacketAsync(PacketType.Pong, pkt.Payload, ct: ct);
                        break;
                    }
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException) { }
        finally
        {
            if (registeredId is not null && _peers.TryGetValue(registeredId, out var current) && ReferenceEquals(current.Channel, channel))
            {
                _peers.TryRemove(registeredId, out _);
            }
        }
    }

    public async Task HandleSessionPipeAsync(WebSocket ws, string token, string role, CancellationToken ct)
    {
        CleanupExpiredSessions();
        if (!_sessions.TryGetValue(token, out var session))
        {
            await ws.CloseAsync(WebSocketCloseStatus.PolicyViolation, "Unknown session token", CancellationToken.None);
            return;
        }

        bool isInitiator = string.Equals(role, "initiator", StringComparison.OrdinalIgnoreCase);
        bool isTarget = string.Equals(role, "target", StringComparison.OrdinalIgnoreCase);
        if (!isInitiator && !isTarget)
        {
            await ws.CloseAsync(WebSocketCloseStatus.PolicyViolation, "Invalid session role", CancellationToken.None);
            return;
        }

        bool duplicate = false;
        lock (session)
        {
            if (isInitiator)
            {
                if (session.InitiatorAttached) duplicate = true;
                else { session.InitiatorAttached = true; session.InitiatorSocket = ws; }
            }
            else
            {
                if (session.TargetAttached) duplicate = true;
                else { session.TargetAttached = true; session.TargetSocket = ws; }
            }

            if (!duplicate && session.InitiatorSocket is not null && session.TargetSocket is not null)
                session.BothConnected.TrySetResult();
        }

        if (duplicate)
        {
            await ws.CloseAsync(WebSocketCloseStatus.PolicyViolation, "Role already attached", CancellationToken.None);
            return;
        }

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(20));
            await session.BothConnected.Task.WaitAsync(timeoutCts.Token).ConfigureAwait(false);

            var peerSocket = isInitiator ? session.TargetSocket! : session.InitiatorSocket!;
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, session.SessionCts.Token);
            await ForwardOpaqueFramesAsync(ws, peerSocket, linkedCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException) { }
        finally
        {
            _sessions.TryRemove(token, out _);
            try { session.SessionCts.Cancel(); } catch { }
            TryCloseSocket(ws, "closed");
        }
    }

    private static bool TokensEqual(string a, string b)
    {
        var ba = Encoding.UTF8.GetBytes(a);
        var bb = Encoding.UTF8.GetBytes(b);
        return ba.Length == bb.Length && CryptographicOperations.FixedTimeEquals(ba, bb);
    }

    private static void TryCloseSocket(WebSocket? socket, string reason)
    {
        if (socket is null || socket.State != WebSocketState.Open) return;
        try { _ = socket.CloseAsync(WebSocketCloseStatus.NormalClosure, reason, CancellationToken.None); } catch { }
    }

    private async Task ForwardOpaqueFramesAsync(WebSocket src, WebSocket dst, CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(65536);
        try
        {
            while (src.State == WebSocketState.Open && dst.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                var res = await src.ReceiveAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
                if (res.MessageType == WebSocketMessageType.Close) break;
                if (res.Count > 0)
                {
                    Interlocked.Add(ref _totalRelayedBytes, res.Count);
                    await dst.SendAsync(buffer.AsMemory(0, res.Count), res.MessageType, res.EndOfMessage, ct).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
