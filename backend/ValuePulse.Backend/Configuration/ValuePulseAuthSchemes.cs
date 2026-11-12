namespace ValuePulse.Backend.API.Configuration;

/// <summary>Authentication scheme names for BFF + policy forwarding.</summary>
public static class ValuePulseAuthSchemes
{
    /// <summary>Forwards to cookie or JWT bearer based on the <c>Authorization</c> header.</summary>
    public const string CookieOrBearer = nameof(CookieOrBearer);

    public const string Microsoft = nameof(Microsoft);
    public const string GitHub = nameof(GitHub);
}
