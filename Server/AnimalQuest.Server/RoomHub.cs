using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace AnimalQuest.Server;

public sealed class RoomHub
{
    private const int RoomCapacity = 8;
    private const double MoveSpeed = 5d;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly ConcurrentDictionary<string, Room> rooms = new(StringComparer.OrdinalIgnoreCase);
    private readonly ILogger<RoomHub> logger;

    public RoomHub(ILogger<RoomHub> logger)
    {
        this.logger = logger;
    }

    public bool TryJoin(
        string roomCode,
        PlayerDocument profile,
        int requestedLevel,
        WebSocket socket,
        out PlayerConnection? connection)
    {
        if (requestedLevel is < 1 or > 24)
        {
            connection = null;
            return false;
        }

        while (true)
        {
            Room room = rooms.GetOrAdd(roomCode, _ => new Room());
            lock (room.Gate)
            {
                if (!rooms.TryGetValue(roomCode, out Room? currentRoom) || !ReferenceEquals(currentRoom, room))
                {
                    continue;
                }

                if (room.Players.Count >= RoomCapacity ||
                    room.Players.ContainsKey(profile.PlayerId) ||
                    (room.Players.Count > 0 && room.CurrentLevel != requestedLevel))
                {
                    connection = null;
                    return false;
                }

                if (room.Players.Count == 0)
                {
                    room.CurrentLevel = requestedLevel;
                }
                connection = new PlayerConnection(profile, socket)
                {
                    RoomCode = roomCode,
                    X = room.Players.Count * 2d - 6d,
                    Z = -10d
                };
                room.Players.Add(profile.PlayerId, connection);
                return true;
            }
        }
    }

    public void Leave(PlayerConnection connection)
    {
        if (!rooms.TryGetValue(connection.RoomCode, out Room? room))
        {
            return;
        }

        lock (room.Gate)
        {
            room.Players.Remove(connection.PlayerId);
            if (room.Players.Count == 0)
            {
                rooms.TryRemove(new KeyValuePair<string, Room>(connection.RoomCode, room));
            }
        }
    }

    public bool Move(PlayerConnection connection, double desiredX, double desiredZ)
    {
        if (!double.IsFinite(desiredX) || !double.IsFinite(desiredZ) ||
            !rooms.TryGetValue(connection.RoomCode, out Room? room))
        {
            return false;
        }

        lock (room.Gate)
        {
            if (!room.Players.TryGetValue(connection.PlayerId, out PlayerConnection? current) ||
                !ReferenceEquals(current, connection))
            {
                return false;
            }

            DateTime now = DateTime.UtcNow;
            if (connection.LastMoveUtc != default && (now - connection.LastMoveUtc).TotalMilliseconds < 50d)
            {
                return false;
            }
            double elapsed = connection.LastMoveUtc == default
                ? 0.1d
                : Math.Clamp((now - connection.LastMoveUtc).TotalSeconds, 0d, 0.2d);
            connection.LastMoveUtc = now;

            double deltaX = Math.Clamp(desiredX, -13d, 13d) - connection.X;
            double deltaZ = Math.Clamp(desiredZ, -11d, 21d) - connection.Z;
            double distance = Math.Sqrt(deltaX * deltaX + deltaZ * deltaZ);
            double maxDistance = MoveSpeed * elapsed;
            if (distance > maxDistance && distance > 0d)
            {
                double scale = maxDistance / distance;
                deltaX *= scale;
                deltaZ *= scale;
            }

            connection.X = Math.Clamp(connection.X + deltaX, -13d, 13d);
            connection.Z = Math.Clamp(connection.Z + deltaZ, -11d, 21d);
            return true;
        }
    }

    public async Task BroadcastSnapshotAsync(string roomCode, CancellationToken cancellationToken)
    {
        if (!rooms.TryGetValue(roomCode, out Room? room))
        {
            return;
        }

        PlayerConnection[] recipients;
        PlayerState[] players;
        lock (room.Gate)
        {
            recipients = room.Players.Values.ToArray();
            players = recipients.Select(player => new PlayerState
            {
                PlayerId = player.PlayerId,
                DisplayName = player.DisplayName,
                X = player.X,
                Z = player.Z
            }).ToArray();
        }

        ServerMessage message = new() { Type = "state", Players = players };
        foreach (PlayerConnection recipient in recipients)
        {
            try
            {
                await recipient.SendAsync(message, cancellationToken);
            }
            catch (WebSocketException exception)
            {
                logger.LogDebug(exception, "Removing disconnected player {PlayerId} from room {RoomCode}.",
                    recipient.PlayerId, roomCode);
                Leave(recipient);
            }
        }
    }

    public string CreateWelcome(PlayerConnection connection)
    {
        if (!rooms.TryGetValue(connection.RoomCode, out Room? room))
        {
            throw new InvalidOperationException("The player's room no longer exists.");
        }

        PlayerState[] players;
        lock (room.Gate)
        {
            players = room.Players.Values.Select(player => new PlayerState
            {
                PlayerId = player.PlayerId,
                DisplayName = player.DisplayName,
                X = player.X,
                Z = player.Z
            }).ToArray();
        }

        return Serialize(new ServerMessage
        {
            Type = "welcome",
            Room = connection.RoomCode,
            CurrentLevel = room.CurrentLevel,
            Profile = new PlayerProfile(
                connection.PlayerId,
                connection.DisplayName,
                connection.Profile.CurrentLevel,
                connection.Profile.Collection),
            Players = players
        });
    }

    public static string Serialize(object message)
    {
        return JsonSerializer.Serialize(message, JsonOptions);
    }

    private sealed class Room
    {
        public object Gate { get; } = new();
        public Dictionary<string, PlayerConnection> Players { get; } = new(StringComparer.Ordinal);
        public int CurrentLevel { get; set; } = 1;
    }
}

public sealed class PlayerConnection
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly SemaphoreSlim sendLock = new(1, 1);
    private readonly WebSocket socket;

    public PlayerConnection(PlayerDocument profile, WebSocket socket)
    {
        Profile = profile;
        this.socket = socket;
        PlayerId = profile.PlayerId;
        DisplayName = profile.DisplayName;
    }

    public PlayerDocument Profile { get; }
    public string PlayerId { get; }
    public string DisplayName { get; }
    public string RoomCode { get; set; } = "";
    public double X { get; set; }
    public double Z { get; set; }
    public DateTime LastMoveUtc { get; set; }

    public async Task SendAsync(object message, CancellationToken cancellationToken)
    {
        if (socket.State != WebSocketState.Open)
        {
            return;
        }

        byte[] payload = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message, JsonOptions));
        await sendLock.WaitAsync(cancellationToken);
        try
        {
            if (socket.State == WebSocketState.Open)
            {
                await socket.SendAsync(new ArraySegment<byte>(payload), WebSocketMessageType.Text, true, cancellationToken);
            }
        }
        finally
        {
            sendLock.Release();
        }
    }
}

public sealed class ClientMessage
{
    public string Type { get; set; } = "";
    public string PlayerId { get; set; } = "";
    public string AccessToken { get; set; } = "";
    public string Room { get; set; } = "";
    public int CurrentLevel { get; set; } = 1;
    public double X { get; set; }
    public double Z { get; set; }
}

public sealed class ServerMessage
{
    public string Type { get; set; } = "";
    public string? Room { get; set; }
    public string? Message { get; set; }
    public int CurrentLevel { get; set; }
    public PlayerProfile? Profile { get; set; }
    public PlayerState[]? Players { get; set; }
}

public sealed class PlayerState
{
    public string PlayerId { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public double X { get; set; }
    public double Z { get; set; }
}
