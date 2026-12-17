using MongoDB.Bson.Serialization.Attributes;

namespace AnimalQuest.Server;

public sealed class PlayerDocument
{
    [BsonId]
    public string PlayerId { get; set; } = "";

    public string DisplayName { get; set; } = "Explorer";
    public string AccessTokenHash { get; set; } = "";
    public int CurrentLevel { get; set; } = 1;
    public List<string> Collection { get; set; } = new();
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed record GuestSession(string PlayerId, string AccessToken, string DisplayName);
public sealed record PlayerProfile(string PlayerId, string DisplayName, int CurrentLevel, List<string> Collection);
