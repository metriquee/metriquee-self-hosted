using System.Globalization;
using System.Text.Json;
using Metriquee.Shared.Contracts;

namespace Metriquee.IngestApi.Otlp;

/// <summary>The spans of one OTLP resource, with the resource attributes Metriquee files them under.</summary>
public sealed record OtlpResourceSpans(string? Service, string? Environment, string? Release, string? Host,
    List<SpanDto> Spans);

/// <summary>
///     Reads an OTLP <c>ExportTraceServiceRequest</c> (opentelemetry-proto, trace/v1), as protobuf
///     (<c>application/x-protobuf</c>) or as OTLP JSON (<c>application/json</c>: hex ids, int64 as strings).
///     Spans with invalid ids are skipped. Each span keeps at most <see cref="MaxAttributes" /> attributes of at
///     most <see cref="MaxValueLength" /> characters, and <see cref="MaxEvents" /> events.
/// </summary>
public static class OtlpTraceDecoder
{
    public const int MaxAttributes = 64;
    public const int MaxValueLength = 4096;
    public const int MaxEvents = 32;
    private const int MaxNameLength = 512;

    private static readonly string[] Kinds = ["unspecified", "internal", "server", "client", "producer", "consumer"];
    private static readonly string[] Statuses = ["unset", "ok", "error"];

    // ---- protobuf ----

    public static List<OtlpResourceSpans> DecodeProtobuf(ReadOnlySpan<byte> body)
    {
        var result = new List<OtlpResourceSpans>();
        var reader = new ProtoReader(body);
        while (reader.Next(out var field, out var wire))
            if (field == 1 && wire == ProtoReader.LengthDelimited) result.Add(ReadResourceSpans(reader.ReadBytes()));
            else reader.Skip(wire);
        return result;
    }

    private static OtlpResourceSpans ReadResourceSpans(ReadOnlySpan<byte> data)
    {
        var resource = new Dictionary<string, string>();
        var spans = new List<SpanBuilder>();
        var reader = new ProtoReader(data);
        while (reader.Next(out var field, out var wire))
        {
            if (wire != ProtoReader.LengthDelimited)
            {
                reader.Skip(wire);
                continue;
            }

            var bytes = reader.ReadBytes();
            if (field == 1) ReadAttributesOf(bytes, attributesField: 1, resource);
            else if (field == 2) ReadScopeSpans(bytes, spans);
        }

        return Group(resource, spans);
    }

    // Reads the repeated KeyValue field of a message (Resource.attributes is field 1).
    private static void ReadAttributesOf(ReadOnlySpan<byte> data, int attributesField, Dictionary<string, string> into)
    {
        var reader = new ProtoReader(data);
        while (reader.Next(out var field, out var wire))
            if (field == attributesField && wire == ProtoReader.LengthDelimited) ReadKeyValue(reader.ReadBytes(), into);
            else reader.Skip(wire);
    }

    private static void ReadScopeSpans(ReadOnlySpan<byte> data, List<SpanBuilder> spans)
    {
        string? scope = null;
        var start = spans.Count;
        var reader = new ProtoReader(data);
        while (reader.Next(out var field, out var wire))
        {
            if (wire != ProtoReader.LengthDelimited)
            {
                reader.Skip(wire);
                continue;
            }

            var bytes = reader.ReadBytes();
            if (field == 1) scope = ReadScopeName(bytes);
            else if (field == 2 && ReadSpan(bytes) is { } span) spans.Add(span);
        }

        for (var i = start; i < spans.Count; i++) spans[i].Scope = scope;
    }

    private static string? ReadScopeName(ReadOnlySpan<byte> data)
    {
        var reader = new ProtoReader(data);
        while (reader.Next(out var field, out var wire))
            if (field == 1 && wire == ProtoReader.LengthDelimited) return Cut(reader.ReadString(), MaxNameLength);
            else reader.Skip(wire);
        return null;
    }

    private static SpanBuilder? ReadSpan(ReadOnlySpan<byte> data)
    {
        var span = new SpanBuilder();
        var reader = new ProtoReader(data);
        while (reader.Next(out var field, out var wire))
        {
            switch (field, wire)
            {
                case (1, ProtoReader.LengthDelimited): span.TraceId = Hex(reader.ReadBytes(), 16); break;
                case (2, ProtoReader.LengthDelimited): span.SpanId = Hex(reader.ReadBytes(), 8); break;
                case (4, ProtoReader.LengthDelimited): span.ParentSpanId = Hex(reader.ReadBytes(), 8); break;
                case (5, ProtoReader.LengthDelimited): span.Name = reader.ReadString(); break;
                case (6, ProtoReader.Varint): span.Kind = (int)reader.ReadVarint(); break;
                case (7, ProtoReader.Fixed64): span.StartNanos = reader.ReadFixed64(); break;
                case (8, ProtoReader.Fixed64): span.EndNanos = reader.ReadFixed64(); break;
                case (9, ProtoReader.LengthDelimited):
                    if (span.Attributes.Count < MaxAttributes) ReadKeyValue(reader.ReadBytes(), span.Attributes);
                    else reader.Skip(wire);
                    break;
                case (11, ProtoReader.LengthDelimited):
                    if (span.Events.Count < MaxEvents) span.Events.Add(ReadEvent(reader.ReadBytes()));
                    else reader.Skip(wire);
                    break;
                case (15, ProtoReader.LengthDelimited): ReadStatus(reader.ReadBytes(), span); break;
                default: reader.Skip(wire); break;
            }
        }

        return span.IsValid ? span : null;
    }

    private static SpanEventItemDto ReadEvent(ReadOnlySpan<byte> data)
    {
        ulong time = 0;
        var name = string.Empty;
        var attributes = new Dictionary<string, string>();
        var reader = new ProtoReader(data);
        while (reader.Next(out var field, out var wire))
        {
            switch (field, wire)
            {
                case (1, ProtoReader.Fixed64): time = reader.ReadFixed64(); break;
                case (2, ProtoReader.LengthDelimited): name = reader.ReadString(); break;
                case (3, ProtoReader.LengthDelimited):
                    if (attributes.Count < MaxAttributes) ReadKeyValue(reader.ReadBytes(), attributes);
                    else reader.Skip(wire);
                    break;
                default: reader.Skip(wire); break;
            }
        }

        return new SpanEventItemDto
        {
            Timestamp = FromNanos(time), Name = Cut(name, MaxNameLength),
            Attributes = attributes.Count > 0 ? attributes : null
        };
    }

    private static void ReadStatus(ReadOnlySpan<byte> data, SpanBuilder span)
    {
        var reader = new ProtoReader(data);
        while (reader.Next(out var field, out var wire))
        {
            switch (field, wire)
            {
                case (2, ProtoReader.LengthDelimited): span.StatusMessage = reader.ReadString(); break;
                case (3, ProtoReader.Varint): span.StatusCode = (int)reader.ReadVarint(); break;
                default: reader.Skip(wire); break;
            }
        }
    }

    private static void ReadKeyValue(ReadOnlySpan<byte> data, Dictionary<string, string> into)
    {
        string? key = null;
        string? value = null;
        var reader = new ProtoReader(data);
        while (reader.Next(out var field, out var wire))
        {
            if (field == 1 && wire == ProtoReader.LengthDelimited) key = reader.ReadString();
            else if (field == 2 && wire == ProtoReader.LengthDelimited) value = ReadAnyValue(reader.ReadBytes());
            else reader.Skip(wire);
        }

        if (!string.IsNullOrEmpty(key) && key.Length <= MaxNameLength)
            into[key] = Cut(value ?? string.Empty, MaxValueLength);
    }

    // AnyValue as text: scalars as they read, arrays and key-value lists as JSON, bytes as base64.
    private static string ReadAnyValue(ReadOnlySpan<byte> data)
    {
        var reader = new ProtoReader(data);
        while (reader.Next(out var field, out var wire))
        {
            switch (field, wire)
            {
                case (1, ProtoReader.LengthDelimited): return reader.ReadString();
                case (2, ProtoReader.Varint): return reader.ReadVarint() != 0 ? "true" : "false";
                case (3, ProtoReader.Varint): return ((long)reader.ReadVarint()).ToString(CultureInfo.InvariantCulture);
                case (4, ProtoReader.Fixed64):
                    return BitConverter.UInt64BitsToDouble(reader.ReadFixed64()).ToString("R", CultureInfo.InvariantCulture);
                case (5, ProtoReader.LengthDelimited):
                {
                    var values = new List<string>();
                    var array = new ProtoReader(reader.ReadBytes());
                    while (array.Next(out var f, out var w))
                        if (f == 1 && w == ProtoReader.LengthDelimited) values.Add(ReadAnyValue(array.ReadBytes()));
                        else array.Skip(w);
                    return JsonSerializer.Serialize(values);
                }
                case (6, ProtoReader.LengthDelimited):
                {
                    var map = new Dictionary<string, string>();
                    ReadAttributesOf(reader.ReadBytes(), attributesField: 1, map);
                    return JsonSerializer.Serialize(map);
                }
                case (7, ProtoReader.LengthDelimited): return Convert.ToBase64String(reader.ReadBytes());
                default: reader.Skip(wire); break;
            }
        }

        return string.Empty;
    }

    private static string? Hex(ReadOnlySpan<byte> bytes, int length) =>
        bytes.Length == length && bytes.ContainsAnyExcept((byte)0) ? Convert.ToHexStringLower(bytes) : null;

    // ---- OTLP JSON ----

    public static List<OtlpResourceSpans> DecodeJson(ReadOnlySpan<byte> body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body.ToArray());
            var result = new List<OtlpResourceSpans>();
            if (!doc.RootElement.TryGetProperty("resourceSpans", out var resourceSpans)
                || resourceSpans.ValueKind != JsonValueKind.Array)
                return result;

            foreach (var rs in resourceSpans.EnumerateArray())
            {
                var resource = new Dictionary<string, string>();
                if (rs.TryGetProperty("resource", out var r) && r.TryGetProperty("attributes", out var ra))
                    JsonAttributes(ra, resource, int.MaxValue);

                var spans = new List<SpanBuilder>();
                if (rs.TryGetProperty("scopeSpans", out var scopeSpans) && scopeSpans.ValueKind == JsonValueKind.Array)
                    foreach (var ss in scopeSpans.EnumerateArray())
                    {
                        var scope = ss.TryGetProperty("scope", out var sc) && sc.TryGetProperty("name", out var sn)
                            ? Cut(sn.GetString() ?? string.Empty, MaxNameLength)
                            : null;
                        if (!ss.TryGetProperty("spans", out var list) || list.ValueKind != JsonValueKind.Array) continue;
                        foreach (var s in list.EnumerateArray())
                            if (JsonSpan(s) is { } span)
                            {
                                span.Scope = scope;
                                spans.Add(span);
                            }
                    }

                result.Add(Group(resource, spans));
            }

            return result;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            throw new FormatException("The body is not valid OTLP JSON.", ex);
        }
    }

    private static SpanBuilder? JsonSpan(JsonElement s)
    {
        var span = new SpanBuilder
        {
            TraceId = JsonHex(s, "traceId", 16),
            SpanId = JsonHex(s, "spanId", 8),
            ParentSpanId = JsonHex(s, "parentSpanId", 8),
            Name = s.TryGetProperty("name", out var n) ? n.GetString() ?? string.Empty : string.Empty,
            Kind = s.TryGetProperty("kind", out var k) ? JsonEnum(k, Kinds, "SPAN_KIND_") : 0,
            StartNanos = JsonUInt64(s, "startTimeUnixNano"),
            EndNanos = JsonUInt64(s, "endTimeUnixNano")
        };
        if (s.TryGetProperty("attributes", out var attributes)) JsonAttributes(attributes, span.Attributes, MaxAttributes);
        if (s.TryGetProperty("events", out var events) && events.ValueKind == JsonValueKind.Array)
            foreach (var e in events.EnumerateArray().Take(MaxEvents))
            {
                var ea = new Dictionary<string, string>();
                if (e.TryGetProperty("attributes", out var a)) JsonAttributes(a, ea, MaxAttributes);
                span.Events.Add(new SpanEventItemDto
                {
                    Timestamp = FromNanos(JsonUInt64(e, "timeUnixNano")),
                    Name = Cut(e.TryGetProperty("name", out var en) ? en.GetString() ?? string.Empty : string.Empty,
                        MaxNameLength),
                    Attributes = ea.Count > 0 ? ea : null
                });
            }

        if (s.TryGetProperty("status", out var status))
        {
            if (status.TryGetProperty("code", out var code)) span.StatusCode = JsonEnum(code, Statuses, "STATUS_CODE_");
            if (status.TryGetProperty("message", out var message)) span.StatusMessage = message.GetString();
        }

        return span.IsValid ? span : null;
    }

    private static void JsonAttributes(JsonElement list, Dictionary<string, string> into, int max)
    {
        if (list.ValueKind != JsonValueKind.Array) return;
        foreach (var kv in list.EnumerateArray())
        {
            if (into.Count >= max) return;
            if (!kv.TryGetProperty("key", out var key) || key.GetString() is not { Length: > 0 and <= MaxNameLength } name)
                continue;
            into[name] = Cut(kv.TryGetProperty("value", out var v) ? JsonAnyValue(v) : string.Empty, MaxValueLength);
        }
    }

    private static string JsonAnyValue(JsonElement v)
    {
        if (v.ValueKind != JsonValueKind.Object) return string.Empty;
        foreach (var p in v.EnumerateObject())
            switch (p.Name)
            {
                case "stringValue": return p.Value.GetString() ?? string.Empty;
                case "boolValue": return p.Value.GetBoolean() ? "true" : "false";
                case "intValue":
                case "doubleValue":
                    return p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString()! : p.Value.GetRawText();
                case "bytesValue": return p.Value.GetString() ?? string.Empty;
                case "arrayValue":
                    return JsonSerializer.Serialize(p.Value.TryGetProperty("values", out var values)
                                                    && values.ValueKind == JsonValueKind.Array
                        ? values.EnumerateArray().Select(JsonAnyValue).ToList()
                        : []);
                case "kvlistValue":
                {
                    var map = new Dictionary<string, string>();
                    if (p.Value.TryGetProperty("values", out var kvs)) JsonAttributes(kvs, map, int.MaxValue);
                    return JsonSerializer.Serialize(map);
                }
            }

        return string.Empty;
    }

    private static string? JsonHex(JsonElement s, string name, int bytes)
    {
        if (!s.TryGetProperty(name, out var v) || v.GetString() is not { } hex || hex.Length != bytes * 2) return null;
        try
        {
            return Hex(Convert.FromHexString(hex), bytes);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static ulong JsonUInt64(JsonElement s, string name) =>
        !s.TryGetProperty(name, out var v) ? 0
        : v.ValueKind == JsonValueKind.String ? ulong.TryParse(v.GetString(), out var parsed) ? parsed : 0
        : v.TryGetUInt64(out var number) ? number : 0;

    // Enums come as numbers, or as their protobuf names ("SPAN_KIND_SERVER").
    private static int JsonEnum(JsonElement v, string[] names, string prefix)
    {
        if (v.ValueKind == JsonValueKind.Number) return v.TryGetInt32(out var n) ? n : 0;
        var text = v.GetString() ?? string.Empty;
        if (text.StartsWith(prefix, StringComparison.Ordinal)) text = text[prefix.Length..];
        var index = Array.FindIndex(names, x => x.Equals(text, StringComparison.OrdinalIgnoreCase));
        return Math.Max(0, index);
    }

    // ---- shared ----

    private static OtlpResourceSpans Group(Dictionary<string, string> resource, List<SpanBuilder> spans)
    {
        var service = Attr(resource, "service.name");
        return new OtlpResourceSpans(
            service,
            Attr(resource, "deployment.environment.name") ?? Attr(resource, "deployment.environment"),
            Attr(resource, "service.version"),
            Attr(resource, "host.name"),
            spans.Select(s => s.Build(service)).ToList());
    }

    private static string? Attr(Dictionary<string, string> attributes, string key) =>
        attributes.TryGetValue(key, out var value) && value.Length > 0 ? Cut(value, 128) : null;

    private static DateTimeOffset FromNanos(ulong nanos) =>
        nanos == 0 ? DateTimeOffset.UnixEpoch : DateTimeOffset.UnixEpoch.AddTicks((long)Math.Min(nanos / 100, (ulong)(DateTimeOffset.MaxValue - DateTimeOffset.UnixEpoch).Ticks));

    private static string Cut(string value, int max) => value.Length <= max ? value : value[..max];

    private sealed class SpanBuilder
    {
        public string? TraceId, SpanId, ParentSpanId, Scope, StatusMessage;
        public string Name = string.Empty;
        public int Kind, StatusCode;
        public ulong StartNanos, EndNanos;
        public readonly Dictionary<string, string> Attributes = new();
        public readonly List<SpanEventItemDto> Events = [];

        public bool IsValid => TraceId is not null && SpanId is not null && StartNanos > 0;

        public SpanDto Build(string? service) => new()
        {
            TraceId = TraceId!,
            SpanId = SpanId!,
            ParentSpanId = ParentSpanId,
            Name = Cut(Name.Length > 0 ? Name : "(unnamed)", MaxNameLength),
            Kind = Kind is > 0 and < 6 ? Kinds[Kind] : "internal",
            StartTime = FromNanos(StartNanos),
            DurationMs = EndNanos > StartNanos ? Math.Round((EndNanos - StartNanos) / 1_000_000.0, 3) : 0,
            Status = StatusCode is >= 0 and < 3 ? Statuses[StatusCode] : "unset",
            StatusMessage = string.IsNullOrEmpty(StatusMessage) ? null : Cut(StatusMessage, MaxValueLength),
            Service = service,
            Scope = Scope,
            Attributes = Attributes.Count > 0 ? Attributes : null,
            Events = Events.Count > 0 ? Events : null
        };
    }
}
