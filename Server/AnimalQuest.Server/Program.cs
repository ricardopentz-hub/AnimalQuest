using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.RateLimiting;
using AnimalQuest.Server;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<MongoPlayerStore>();
builder.Services.AddSingleton<RoomHub>();
builder.Services.AddRateLimiter(options =>
{
    options.AddPolicy("guest-creation", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 5,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
    options.AddPolicy("progress-save", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 30,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
});

WebApplication app = builder.Build();
MongoPlayerStore playerStore = app.Services.GetRequiredService<MongoPlayerStore>();
await playerStore.InitializeAsync(app.Lifetime.ApplicationStopping);

app.UseRateLimiter();
app.UseWebSockets();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.MapPost("/api/guests", async Task<IResult> (GuestRequest request, CancellationToken cancellationToken) =>
{
    string displayName = string.IsNullOrWhiteSpace(request.DisplayName)
        ? "Explorer"
        : request.DisplayName.Trim();
    if (displayName.Length > 24)
    {
        return Results.BadRequest(new { error = "Display name must be 24 characters or fewer." });
    }

    GuestSession guest = await playerStore.CreateGuestAsync(displayName, cancellationToken);
    return Results.Ok(guest);
}).RequireRateLimiting("guest-creation");

app.MapPost("/api/progress", async Task<IResult> (ProgressRequest request, CancellationToken cancellationToken) =>
{
    PlayerDocument? player = await playerStore.AuthenticateAsync(
        request.PlayerId,
        request.AccessToken,
        cancellationToken);
    if (player == null)
    {
        return Results.Unauthorized();
    }

    if (request.CurrentLevel is < 1 or > 24 || request.Collection == null || request.Collection.Count > 250)
    {
        return Results.BadRequest(new { error = "Progress data is outside accepted limits." });
    }

    bool saved = await playerStore.SaveProgressAsync(
        player.PlayerId,
        request.CurrentLevel,
        request.Collection,
        cancellationToken);
    return saved ? Results.Ok(new { saved = true }) : Results.NotFound();
}).RequireRateLimiting("progress-save");

app.Map("/ws", async (HttpContext context, MongoPlayerStore store, RoomHub rooms) =>
{
    if (!context.WebSockets.IsWebSocketRequest)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }

    using WebSocket socket = await context.WebSockets.AcceptWebSocketAsync();
    PlayerConnection? connection = null;
    try
    {
        ClientMessage? join = await ReceiveMessageAsync(socket, context.RequestAborted);
        if (join == null || !string.Equals(join.Type, "join", StringComparison.OrdinalIgnoreCase))
        {
            await SendErrorAsync(socket, "Send a join message first.", context.RequestAborted);
            return;
        }

        if (!IsValidRoomCode(join.Room))
        {
            await SendErrorAsync(socket, "Room code must be 3-24 letters, numbers, dashes, or underscores.", context.RequestAborted);
            return;
        }

        PlayerDocument? profile = await store.AuthenticateAsync(
            join.PlayerId,
            join.AccessToken,
            context.RequestAborted);
        if (profile == null)
        {
            await SendErrorAsync(socket, "Guest credentials were not accepted.", context.RequestAborted);
            return;
        }

        if (!rooms.TryJoin(
                join.Room.ToLowerInvariant(),
                profile,
                join.CurrentLevel,
                socket,
                out connection) ||
            connection == null)
        {
            await SendErrorAsync(socket, "That room is full, on another level, or this player is already connected.", context.RequestAborted);
            return;
        }

        await SendTextAsync(socket, rooms.CreateWelcome(connection), context.RequestAborted);
        await rooms.BroadcastSnapshotAsync(connection.RoomCode, context.RequestAborted);

        while (socket.State == WebSocketState.Open && !context.RequestAborted.IsCancellationRequested)
        {
            ClientMessage? message = await ReceiveMessageAsync(socket, context.RequestAborted);
            if (message == null)
            {
                break;
            }

            if (string.Equals(message.Type, "move", StringComparison.OrdinalIgnoreCase) &&
                rooms.Move(connection, message.X, message.Z))
            {
                await rooms.BroadcastSnapshotAsync(connection.RoomCode, context.RequestAborted);
            }
        }
    }
    catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
    {
    }
    catch (WebSocketException exception)
    {
        app.Logger.LogDebug(exception, "WebSocket disconnected.");
    }
    catch (JsonException exception)
    {
        app.Logger.LogDebug(exception, "Rejected malformed WebSocket message.");
    }
    finally
    {
        if (connection != null)
        {
            rooms.Leave(connection);
            await rooms.BroadcastSnapshotAsync(connection.RoomCode, CancellationToken.None);
        }
    }
});

app.Run();

static bool IsValidRoomCode(string room)
{
    return !string.IsNullOrWhiteSpace(room) && room.Length is >= 3 and <= 24 &&
        room.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_');
}

static async Task<ClientMessage?> ReceiveMessageAsync(WebSocket socket, CancellationToken cancellationToken)
{
    using MemoryStream payload = new();
    byte[] buffer = new byte[4096];
    while (true)
    {
        WebSocketReceiveResult result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken);
        if (result.MessageType == WebSocketMessageType.Close)
        {
            return null;
        }

        if (result.MessageType != WebSocketMessageType.Text || payload.Length + result.Count > 8192)
        {
            throw new WebSocketException("Invalid or oversized WebSocket message.");
        }

        payload.Write(buffer, 0, result.Count);
        if (result.EndOfMessage)
        {
            break;
        }
    }

    return JsonSerializer.Deserialize<ClientMessage>(
        payload.ToArray(),
        new JsonSerializerOptions(JsonSerializerDefaults.Web));
}

static async Task SendErrorAsync(WebSocket socket, string message, CancellationToken cancellationToken)
{
    string json = RoomHub.Serialize(new ServerMessage { Type = "error", Message = message });
    await SendTextAsync(socket, json, cancellationToken);
}

static async Task SendTextAsync(WebSocket socket, string message, CancellationToken cancellationToken)
{
    byte[] payload = Encoding.UTF8.GetBytes(message);
    await socket.SendAsync(new ArraySegment<byte>(payload), WebSocketMessageType.Text, true, cancellationToken);
}

public sealed class GuestRequest
{
    public string DisplayName { get; set; } = "Explorer";
}

public sealed class ProgressRequest
{
    public string PlayerId { get; set; } = "";
    public string AccessToken { get; set; } = "";
    public int CurrentLevel { get; set; } = 1;
    public List<string>? Collection { get; set; } = new();
}
