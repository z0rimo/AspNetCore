using Microsoft.AspNetCore.Authentication.OAuth;

namespace Zolab.AspNetCore.Authentication.Kakao.Authentication;

/// <summary>
/// Manages specific parameters used during the Kakao authentication challenge.
/// </summary>
public class KakaoChallengeProperties : OAuthChallengeProperties
{
    /// <summary>
    /// The key of the 'prompt' authorization parameter.
    /// </summary>
    public const string PromptParameterKey = "prompt";

    /// <summary>
    /// The key of the 'nonce' authorization parameter.
    /// </summary>
    public const string NonceParameterKey = "nonce";

    /// <summary>
    /// Initializes a new instance of <see cref="KakaoChallengeProperties"/>.
    /// </summary>
    public KakaoChallengeProperties()
    { }

    /// <summary>
    /// Initializes a new instance of <see cref="KakaoChallengeProperties"/>.
    /// </summary>
    public KakaoChallengeProperties(IDictionary<string, string?> items)
        : base(items)
    { }

    /// <summary>
    /// Initializes a new instance of <see cref="KakaoChallengeProperties"/>.
    /// </summary>
    public KakaoChallengeProperties(IDictionary<string, string?> items, IDictionary<string, object?> parameters)
        : base(items, parameters)
    { }

    /// <summary>
    /// Gets or sets the 'prompt' parameter value used during the authentication challenge.
    /// Multiple values are comma separated.
    /// </summary>
    public string? Prompt
    {
        get => GetParameter<string>(PromptParameterKey);
        set => SetParameter(PromptParameterKey, value);
    }

    /// <summary>
    /// Gets or sets the 'nonce' parameter value used during the authentication challenge.
    /// </summary>
    /// <remarks>
    /// Only meaningful with Kakao's OpenID Connect option. <see cref="KakaoHandler"/> does not read or validate
    /// ID tokens, so setting this adds no protection by itself.
    /// </remarks>
    public string? Nonce
    {
        get => GetParameter<string>(NonceParameterKey);
        set => SetParameter(NonceParameterKey, value);
    }
}
