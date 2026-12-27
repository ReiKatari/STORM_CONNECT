using System.Reflection;
using Microsoft.AspNetCore.HttpOverrides;
using StormConnect.Protocol;
using StormConnect.Relay;

var rawVersion = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 5, 0, 0);
var serviceVersion = $"{Math.Max(0, rawVersion.Major)}.{Math.Max(0, rawVersion.Minor)}.{Math.Max(0, rawVersion.Build)}";

var port = ProtocolConstants.DefaultRelayPort;
var udpPort = ProtocolConstants.DefaultUdpPunchPort;

if (int.TryParse(Environment.GetEnvironmentVariable("STORM_RELAY_PORT"), out var envPort)) port = envPort;
if (int.TryParse(Environment.GetEnvironmentVariable("STORM_RELAY_UDP_PORT"), out var envUdpPort)) udpPort = envUdpPort;

for (int i = 0; i < args.Length - 1; i++)
{
    if (args[i] == "--port" && int.TryParse(args[i + 1], out var p)) port = p;
    if (args[i] == "--udp-port" && int.TryParse(args[i + 1], out var u)) udpPort = u;
}

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
builder.Services.Configure<ForwardedHeadersOptions>(opts =>
{
    opts.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
});
builder.Services.AddSingleton<RelayHub>();
builder.Services.AddHostedService(sp => new UdpSignalingService(udpPort, sp.GetService<ILogger<UdpSignalingService>>()));

var app = builder.Build();
app.UseForwardedHeaders();
app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });

app.MapGet("/health", (RelayHub hub) => Results.Ok(new
{
    service = "STORM CONNECT Relay",
    version = serviceVersion,
    peersOnline = hub.ActivePeerCount,
    activeSessions = hub.ActiveBridgeCount,
    relayedBytes = hub.TotalRelayedBytes,
    utc = DateTime.UtcNow
}));

async Task HandleWs(HttpContext ctx, RelayHub hub)
{
    if (!ctx.WebSockets.IsWebSocketRequest)
    {
        ctx.Response.StatusCode = 400;
        await ctx.Response.WriteAsync("WebSocket required");
        return;
    }
    using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
    var remoteIp = ctx.Connection.RemoteIpAddress?.ToString() ?? "";
    await hub.HandleControlSocketAsync(ws, remoteIp, ctx.RequestAborted);
}

app.Map("/connect-relay", HandleWs);
app.Map("/ws", HandleWs);

app.Map("/session/{token}", async (HttpContext ctx, string token, RelayHub hub) =>
{
    if (!ctx.WebSockets.IsWebSocketRequest)
    {
        ctx.Response.StatusCode = 400;
        await ctx.Response.WriteAsync("WebSocket required");
        return;
    }
    var role = ctx.Request.Query["role"].ToString();
    using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
    await hub.HandleSessionPipeAsync(ws, token, role, ctx.RequestAborted);
});

app.Run();
