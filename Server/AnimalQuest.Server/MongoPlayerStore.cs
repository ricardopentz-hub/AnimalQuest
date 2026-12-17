using System.Security.Cryptography;
using System.Text;
using MongoDB.Bson;
using MongoDB.Driver;

namespace AnimalQuest.Server;

public sealed class MongoPlayerStore
{
    private readonly IMongoDatabase database;
    private readonly IMongoCollection<PlayerDocument> players;

    public MongoPlayerStore(IConfiguration configuration)
    {
        string connectionString = configuration["MONGODB_URI"] ?? "mongodb://localhost:27017";
        string databaseName = configuration["MONGODB_DATABASE"] ?? "AnimalQuest";
        MongoClient client = new(connectionString);
        database = client.GetDatabase(databaseName);
        players = database.GetCollection<PlayerDocument>("players");
    }

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await database.RunCommandAsync<BsonDocument>(
            new BsonDocument("ping", 1),
            cancellationToken: cancellationToken);
    }

    public async Task<GuestSession> CreateGuestAsync(string displayName, CancellationToken cancellationToken)
    {
        string playerId = Guid.NewGuid().ToString("N");
        string accessToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        PlayerDocument player = new()
        {
            PlayerId = playerId,
            DisplayName = displayName,
            AccessTokenHash = HashToken(accessToken)
        };

        await players.InsertOneAsync(player, cancellationToken: cancellationToken);
        return new GuestSession(playerId, accessToken, displayName);
    }

    public async Task<PlayerDocument?> AuthenticateAsync(
        string playerId,
        string accessToken,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(playerId) || string.IsNullOrWhiteSpace(accessToken))
        {
            return null;
        }

        PlayerDocument? player = await players.Find(item => item.PlayerId == playerId)
            .FirstOrDefaultAsync(cancellationToken);
        if (player == null)
        {
            return null;
        }

        byte[] expected = Encoding.ASCII.GetBytes(player.AccessTokenHash);
        byte[] actual = Encoding.ASCII.GetBytes(HashToken(accessToken));
        return CryptographicOperations.FixedTimeEquals(expected, actual) ? player : null;
    }

    public async Task<bool> SaveProgressAsync(
        string playerId,
        int currentLevel,
        IReadOnlyCollection<string> collection,
        CancellationToken cancellationToken)
    {
        List<string> safeCollection = collection
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Select(item => item.Trim())
            .Where(item => item.Length <= 80)
            .Distinct(StringComparer.Ordinal)
            .Take(250)
            .ToList();

        UpdateDefinition<PlayerDocument> update = Builders<PlayerDocument>.Update
            .Set(player => player.CurrentLevel, Math.Clamp(currentLevel, 1, 24))
            .Set(player => player.Collection, safeCollection)
            .Set(player => player.UpdatedAtUtc, DateTime.UtcNow);

        UpdateResult result = await players.UpdateOneAsync(
            player => player.PlayerId == playerId,
            update,
            cancellationToken: cancellationToken);
        return result.MatchedCount == 1;
    }

    private static string HashToken(string token)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    }
}
