using System.Text;

namespace Metriquee.QueryApi.Common;

public static class Pager
{
    /// <summary>
    ///     Builds a page from a list fetched with <c>limit + 1</c> rows: if an extra row came back there
    ///     is a next page, whose cursor points at the last returned row.
    /// </summary>
    public static Paged<TItem> Build<TDoc, TItem>(
        List<TDoc> docs, int limit, Func<TDoc, TItem> map, Func<TDoc, Cursor> cursorOf)
    {
        string? next = null;
        if (docs.Count > limit)
        {
            next = cursorOf(docs[limit - 1]).Encode();
            docs = docs.GetRange(0, limit);
        }

        return new Paged<TItem>(docs.Select(map).ToList(), next);
    }
}

/// <summary>Offset cursor for aggregated lists (exception groups) where keyset paging is awkward.</summary>
public static class OffsetCursor
{
    public static int Decode(string? value)
    {
        if (string.IsNullOrEmpty(value)) return 0;
        try
        {
            return int.TryParse(Encoding.UTF8.GetString(Base64Url.Decode(value)), out var n) && n >= 0 ? n : 0;
        }
        catch
        {
            return 0;
        }
    }

    public static string Encode(int offset)
    {
        return Base64Url.Encode(Encoding.UTF8.GetBytes(offset.ToString()));
    }
}