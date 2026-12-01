using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Tellio.Core.Infrastructure;

public sealed class HttpStatusException(int statusCode, string body)
    : Exception($"HTTP {statusCode}: {(body.Length > 200 ? body[..200] : body)}")
{
    public int StatusCode { get; } = statusCode;
    public string ResponseBody { get; } = body;
}

public static class HttpExtensions
{
    public static HttpClient SharedHttp { get; } = CreateSharedClient();

    private static HttpClient CreateSharedClient()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            AllowAutoRedirect = true,
        };
        return new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(30)
        };
    }

    public static async Task<byte[]> FetchBytesAsync(
        this HttpClient client,
        HttpRequestMessage request,
        TimeSpan? timeout = null,
        CancellationToken ct = default)
    {
        using var cts = timeout.HasValue
            ? CancellationTokenSource.CreateLinkedTokenSource(ct)
            : null;
        if (cts is not null && timeout.HasValue)
            cts.CancelAfter(timeout.Value);

        var token = cts?.Token ?? ct;
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        var bytes = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var preview = Encoding.UTF8.GetString(bytes);
            throw new HttpStatusException((int)response.StatusCode, preview);
        }
        return bytes;
    }

    public static async Task<string> FetchStringAsync(
        this HttpClient client,
        HttpRequestMessage request,
        TimeSpan? timeout = null,
        CancellationToken ct = default)
    {
        var bytes = await client.FetchBytesAsync(request, timeout, ct).ConfigureAwait(false);
        return Encoding.UTF8.GetString(bytes);
    }
}

public static class UrlEncoding
{
    public static string FormEncode(string value)
    {
        if (string.IsNullOrEmpty(value)) return value;
        var sb = new StringBuilder(value.Length);
        foreach (byte b in Encoding.UTF8.GetBytes(value))
        {
            bool unreserved = (b >= 'A' && b <= 'Z')
                || (b >= 'a' && b <= 'z')
                || (b >= '0' && b <= '9')
                || b == '-' || b == '.' || b == '_' || b == '~';
            if (unreserved) sb.Append((char)b);
            else sb.Append($"%{b:X2}");
        }
        return sb.ToString();
    }

    /// <summary>
    /// Safe as one piece of a URL path: spaces and slashes are escaped, ":" (in episode ids) is kept.
    /// </summary>
    public static string PathEncode(string value)
    {
        if (string.IsNullOrEmpty(value)) return value;
        return Uri.EscapeDataString(value).Replace("%3A", ":", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// Converts Swift Foundation JSONEncoder dates (seconds since 2001-01-01T00:00:00Z)
/// while also accepting ISO-8601 strings on read for maximum resilience.
/// </summary>
public sealed class AppleReferenceDateConverter : JsonConverter<DateTimeOffset>
{
    public static readonly DateTimeOffset AppleEpoch = new(2001, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetDouble(out double seconds))
        {
            return AppleEpoch.AddSeconds(seconds);
        }
        if (reader.TokenType == JsonTokenType.String)
        {
            var str = reader.GetString();
            if (!string.IsNullOrWhiteSpace(str) && DateTimeOffset.TryParse(str, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
                return parsed;
            if (!string.IsNullOrWhiteSpace(str) && double.TryParse(str, NumberStyles.Float, CultureInfo.InvariantCulture, out double strSecs))
                return AppleEpoch.AddSeconds(strSecs);
        }
        throw new JsonException($"Invalid date token {reader.TokenType}");
    }

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
    {
        writer.WriteNumberValue((value.ToUniversalTime() - AppleEpoch).TotalSeconds);
    }
}

public sealed class NullableAppleReferenceDateConverter : JsonConverter<DateTimeOffset?>
{
    private static readonly AppleReferenceDateConverter Inner = new();

    public override DateTimeOffset? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        return Inner.Read(ref reader, typeof(DateTimeOffset), options);
    }

    public override void Write(Utf8JsonWriter writer, DateTimeOffset? value, JsonSerializerOptions options)
    {
        if (value is null) writer.WriteNullValue();
        else Inner.Write(writer, value.Value, options);
    }
}

/// <summary>
/// Xtream panels inconsistently return string vs numeric fields.
/// </summary>
public sealed class FlexibleStringConverter : JsonConverter<string?>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType switch
        {
            JsonTokenType.Null => null,
            JsonTokenType.String => reader.GetString(),
            JsonTokenType.Number => reader.TryGetInt64(out long i)
                ? i.ToString(CultureInfo.InvariantCulture)
                : reader.GetDouble().ToString(CultureInfo.InvariantCulture),
            JsonTokenType.True => "true",
            JsonTokenType.False => "false",
            _ => null
        };
    }

    public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options)
    {
        if (value is null) writer.WriteNullValue();
        else writer.WriteStringValue(value);
    }
}

public sealed class FlexibleIntConverter : JsonConverter<int?>
{
    public override int? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        if (reader.TokenType == JsonTokenType.Number)
        {
            if (reader.TryGetInt32(out int i)) return i;
            if (reader.TryGetDouble(out double d)) return (int)d;
        }
        if (reader.TokenType == JsonTokenType.String)
        {
            var s = reader.GetString();
            if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i)) return i;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) return (int)d;
        }
        return null;
    }

    public override void Write(Utf8JsonWriter writer, int? value, JsonSerializerOptions options)
    {
        if (value.HasValue) writer.WriteNumberValue(value.Value);
        else writer.WriteNullValue();
    }
}

/// <summary>
/// Supports both JSON objects {"123": "BBC"} (Swift 5.6+) and alternating arrays [123, "BBC"].
/// </summary>
public sealed class FlexibleLongStringDictionaryConverter : JsonConverter<Dictionary<long, string>>
{
    public override Dictionary<long, string> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var result = new Dictionary<long, string>();
        if (reader.TokenType == JsonTokenType.StartObject)
        {
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject) return result;
                if (reader.TokenType != JsonTokenType.PropertyName) continue;
                var keyStr = reader.GetString();
                reader.Read();
                var val = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
                if (long.TryParse(keyStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out long key) && val is not null)
                    result[key] = val;
            }
        }
        else if (reader.TokenType == JsonTokenType.StartArray)
        {
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndArray) return result;
                long? key = reader.TokenType switch
                {
                    JsonTokenType.Number when reader.TryGetInt64(out long i) => i,
                    JsonTokenType.String when long.TryParse(reader.GetString(), out long i) => i,
                    _ => null
                };
                if (!reader.Read() || reader.TokenType == JsonTokenType.EndArray) return result;
                var val = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
                if (key.HasValue && val is not null) result[key.Value] = val;
            }
        }
        return result;
    }

    public override void Write(Utf8JsonWriter writer, Dictionary<long, string> value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        foreach (var (k, v) in value)
        {
            writer.WriteString(k.ToString(CultureInfo.InvariantCulture), v);
        }
        writer.WriteEndObject();
    }
}

public static class TellioJson
{
    public static JsonSerializerOptions Default { get; } = CreateDefault();
    public static JsonSerializerOptions SnakeCase { get; } = CreateSnakeCase();

    private static JsonSerializerOptions CreateDefault()
    {
        var opts = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };
        opts.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        opts.Converters.Add(new AppleReferenceDateConverter());
        opts.Converters.Add(new NullableAppleReferenceDateConverter());
        opts.Converters.Add(new FlexibleLongStringDictionaryConverter());
        return opts;
    }

    private static JsonSerializerOptions CreateSnakeCase()
    {
        var opts = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            PropertyNameCaseInsensitive = true,
        };
        opts.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        return opts;
    }
}
