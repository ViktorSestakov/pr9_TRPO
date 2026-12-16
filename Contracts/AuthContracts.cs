using System.Text.Json.Serialization;

namespace pr9_TRPO.Contracts;

public sealed record AuthRequest(string? Login, string? Password);

public sealed record RefreshRequest(
    [property: JsonPropertyName("refresh_token")] string? RefreshToken);

public sealed record TokenPair(
    [property: JsonPropertyName("access_token")] string AccessToken,
    [property: JsonPropertyName("refresh_token")] string RefreshToken);
