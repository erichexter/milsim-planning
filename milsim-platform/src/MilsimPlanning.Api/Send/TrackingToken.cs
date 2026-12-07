using System.Text.Json;
using System.Text.Json.Serialization;

namespace MilsimPlanning.Api.Send;

/// <summary>
/// A bearer for Tracking: the sender's session token or their personal API token (bft_...).
///
/// <para><b>IT CANNOT BE PRINTED BY ACCIDENT.</b> The value is reachable only through
/// <see cref="Bearer"/>, and <see cref="ToString"/> says "[Tracking token]". A log line, an exception
/// message or a string interpolation that names the token therefore shows no secret. (#1049: a token
/// never goes to a log.)</para>
/// </summary>
[JsonConverter(typeof(TrackingTokenJsonConverter))]
public readonly struct TrackingToken
{
    private readonly string? _value;

    public TrackingToken(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("A Tracking token is required.", nameof(value));
        _value = value.Trim();
    }

    /// <summary>The secret, for the Authorization header and nothing else.</summary>
    public string Bearer => _value ?? throw new InvalidOperationException("This is not a Tracking token.");

    public override string ToString() => "[Tracking token]";
}

/// <summary>
/// Reads a token out of Tracking's answer, and REFUSES to write one: a token that reaches a serializer
/// is on its way to a log, a response or a database column, none of which may hold it as text.
/// </summary>
public sealed class TrackingTokenJsonConverter : JsonConverter<TrackingToken>
{
    public override TrackingToken Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        new(reader.GetString() ?? throw new JsonException("A token was expected."));

    public override void Write(Utf8JsonWriter writer, TrackingToken value, JsonSerializerOptions options) =>
        throw new NotSupportedException("A Tracking token is never written out.");
}

/// <summary>
/// Tracking answered with a refusal that has a reason: 400 (a rule the client did not catch first),
/// 401 (the token is revoked or expired), 403 (not allowed), 404, 409. <see cref="Reason"/> is
/// Tracking's machine <c>reason</c> when it sent one; <see cref="Message"/> is its <c>error</c> text.
/// A 5xx is not this: that is <see cref="MilsimPlanning.Api.Auth.TrackingUnavailableException"/>.
/// </summary>
public sealed class TrackingApiException(int status, string? reason, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string? Reason { get; } = reason;
}
