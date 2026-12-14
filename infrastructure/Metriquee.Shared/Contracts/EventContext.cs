using MongoDB.Bson.Serialization.Attributes;

namespace Metriquee.Shared.Contracts;

/// <summary>A request's user as stored on HTTP and exception events.</summary>
// No _id: "Id" here is the app's user id, stored under that name.
[BsonNoId]
public sealed class EventUser
{
    [BsonIgnoreIfNull] public string? Id { get; set; }
    [BsonIgnoreIfNull] public string? Email { get; set; }
    [BsonIgnoreIfNull] public string? Name { get; set; }
}

/// <summary>
///     The user, tags and sample weight an app attaches to its HTTP and exception events (SDK <c>IMetriquee</c>),
///     cleaned before they are stored: tag keys become Mongo field names, and a foreign client may send anything.
/// </summary>
public static class EventContext
{
    public const int MaxTags = 50;
    public const int MaxKeyLength = 64;
    public const int MaxValueLength = 200;

    /// <summary>At most 50 tags with safe, short keys; long values cut. Null when none are left.</summary>
    public static Dictionary<string, string>? Tags(IReadOnlyDictionary<string, string>? tags)
    {
        if (tags is null) return null;
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in tags)
        {
            if (result.Count == MaxTags) break;
            if (!IsSafeKey(key) || value is null) continue;
            result[key] = Cut(value, MaxValueLength)!;
        }

        return result.Count > 0 ? result : null;
    }

    public static EventUser? User(EventUserDto? user)
    {
        if (user is null) return null;
        var clean = new EventUser
        {
            Id = Cut(Blank(user.Id), MaxValueLength),
            Email = Cut(Blank(user.Email), MaxValueLength),
            Name = Cut(Blank(user.Name), MaxValueLength)
        };
        return clean is { Id: null, Email: null, Name: null } ? null : clean;
    }

    /// <summary>How many requests a sampled one stands for (1 / rate); null for an unsampled one (counts as 1).</summary>
    public static double? Weight(double? sampleRate) =>
        sampleRate is > 0 and < 1 ? Math.Round(1 / sampleRate.Value, 6) : null;

    /// <summary>The user and tags as full-text search words ("user:ada@example.com tenant:acme").</summary>
    public static string SearchText(EventUser? user, IReadOnlyDictionary<string, string>? tags)
    {
        var parts = new List<string>();
        if (user?.Id is { } id) parts.Add($"user:{id}");
        if (user?.Email is { } email) parts.Add($"user:{email}");
        if (user?.Name is { } name) parts.Add($"user:{name}");
        if (tags is not null) parts.AddRange(tags.Select(t => $"{t.Key}:{t.Value}"));
        return string.Join(' ', parts);
    }

    // Keys are stored as field names: no empty names, '$' prefixes, dots or control characters.
    public static bool IsSafeKey(string? key) =>
        key is { Length: > 0 and <= MaxKeyLength } && key[0] != '$' && !key.Contains('.') &&
        !key.Any(char.IsControl) && key.Trim() == key;

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? Cut(string? value, int max) => value is not null && value.Length > max ? value[..max] : value;
}
