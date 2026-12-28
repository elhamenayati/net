namespace TodoApp;

/// <summary>
/// What the app needs to know to sign people in. A QloudOS server tells every
/// app it hosts, in QLOUDOS_* environment variables.
/// </summary>
public record QloudosSettings(
    string Desktop, string TokenAddress, string MeAddress, string RedirectAddress,
    string ClientId, string KeyId, string KeyFile)
{
    /// <summary>Reads the settings. Throws if one is missing, so the app never runs open by mistake.</summary>
    public static QloudosSettings Read(IConfiguration configuration)
    {
        string? Find(string name) => configuration[name] is { Length: > 0 } value ? value.TrimEnd('/') : null;
        string Need(string name) => Find(name) ?? throw new InvalidOperationException(
            $"{name} is not set. A QloudOS server sets it for the apps it hosts. " +
            "To run without sign-in on your own computer, add: --sign-in off");

        var domain = Need("QLOUDOS_DOMAIN");
        var auth = Find("QLOUDOS_AUTH_URL") ?? $"https://auth.{domain}";
        var qonnector = Find("QLOUDOS_QONNECTOR_URL") ?? $"https://qonnector.{domain}";
        var address = Need("QLOUDOS_APP_ADDRESS");
        if (!address.Contains("://")) address = $"https://{address}";

        return new QloudosSettings(
            // DESKTOP_ORIGIN is only for trying the app with a stand-in for the desktop.
            Desktop: Find("DESKTOP_ORIGIN") ?? $"https://app.{domain}",
            TokenAddress: $"{auth}/oauth2/token",
            MeAddress: $"{qonnector}/v1/me",
            RedirectAddress: $"{address}/qloudos/callback",
            ClientId: Find("QLOUDOS_CLIENT_ID") ?? $"app-{Need("QLOUDOS_APP_ID")}",
            KeyId: Need("QLOUDOS_APP_KEY_ID"),
            KeyFile: Need("QLOUDOS_APP_KEY_FILE"));
    }
}
