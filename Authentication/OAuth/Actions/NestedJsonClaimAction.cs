using Microsoft.AspNetCore.Authentication.OAuth.Claims;
using System.Security.Claims;
using System.Text.Json;

namespace Zolab.AspNetCore.Authentication.OAuth.Actions;

/// <summary>
/// Maps a value nested three levels deep in the user information JSON to a claim.
/// </summary>
public class NestedJsonClaimAction : JsonSubKeyClaimAction
{
    /// <summary>
    /// Creates a new NestedJsonClaimAction.
    /// </summary>
    /// <param name="claimType">The value to use for Claim.Type when creating a Claim.</param>
    /// <param name="valueType">The value to use for Claim.ValueType when creating a Claim.</param>
    /// <param name="jsonKey">The top level key to look for in the json user data.</param>
    /// <param name="subKey">The second level key to look for in the json user data.</param>
    /// <param name="thirdKey">The third level key to look for in the json user data.</param>
    public NestedJsonClaimAction(string claimType, string valueType, string jsonKey, string subKey, string thirdKey)
        : base(claimType, valueType, jsonKey, subKey)
    {
        ThirdKey = thirdKey;
    }

    /// <inheritdoc />
    public override void Run(JsonElement userData, ClaimsIdentity identity, string issuer)
    {
        var value = GetValue(userData, JsonKey, SubKey, ThirdKey);
        if (!string.IsNullOrEmpty(value))
        {
            identity.AddClaim(new Claim(ClaimType, value, ValueType, issuer));
        }
    }

    // Missing keys, nulls and unexpected shapes are not errors: provider responses vary with user consent.
    private static string? GetValue(JsonElement userData, string jsonKey, string subKey, string thirdKey)
    {
        if (TryGetObjectProperty(userData, jsonKey, out var first) &&
            TryGetObjectProperty(first, subKey, out var second) &&
            TryGetObjectProperty(second, thirdKey, out var value) &&
            value.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
        {
            return value.ToString();
        }

        return null;
    }

    private static bool TryGetObjectProperty(JsonElement element, string key, out JsonElement value)
    {
        value = default;
        return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out value);
    }

    /// <summary>
    /// The third level key to look for in the json user data.
    /// </summary>
    public string ThirdKey { get; }
}
