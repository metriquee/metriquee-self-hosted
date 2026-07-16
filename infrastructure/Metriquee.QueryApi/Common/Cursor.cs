using System.Text;
using MongoDB.Bson;

namespace Metriquee.QueryApi.Common;

/// <summary>
///     Opaque keyset cursor over a <c>(Timestamp desc, _id desc)</c> sort. Encodes the last row's
///     timestamp + ObjectId so the next page resumes after it. Base64url, no padding.
/// </summary>
public readonly record struct Cursor(DateTimeOffset Timestamp, ObjectId Id)
{
    public string Encode()
    {
        var raw = $"{Timestamp.UtcTicks}:{Id}";
        return Base64Url.Encode(Encoding.UTF8.GetBytes(raw));
    }

    public static bool TryDecode(string? value, out Cursor cursor)
    {
        cursor = default;
        if (string.IsNullOrEmpty(value)) return false;

        try
        {
            var raw = Encoding.UTF8.GetString(Base64Url.Decode(value));
            var sep = raw.IndexOf(':');
            if (sep <= 0) return false;

            if (!long.TryParse(raw[..sep], out var ticks)) return false;
            if (!ObjectId.TryParse(raw[(sep + 1)..], out var id)) return false;

            cursor = new Cursor(new DateTimeOffset(ticks, TimeSpan.Zero), id);
            return true;
        }
        catch
        {
            return false;
        }
    }
}

internal static class Base64Url
{
    public static string Encode(byte[] bytes)
    {
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public static byte[] Decode(string value)
    {
        var s = value.Replace('-', '+').Replace('_', '/');
        switch (s.Length % 4)
        {
            case 2: s += "=="; break;
            case 3: s += "="; break;
        }

        return Convert.FromBase64String(s);
    }
}