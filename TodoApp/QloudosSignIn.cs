using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TodoApp;

/// <summary>A sign-in the page has started. The page gives the challenge to the desktop.</summary>
public record SignInStart(string Attempt, string Challenge);

/// <summary>A person's session. The page sends the token with every request.</summary>
public record Session(string Token, string Name, [property: JsonIgnore] DateTimeOffset Expires);

/// <summary>A sign-in that did not work, with the HTTP status and message for the page.</summary>
public class SignInException(int status, string message) : Exception(message)
{
    public int Status => status;
}

/// <summary>
/// Signs people in with QloudOS and remembers who is signed in.
///
/// 1. The page asks for a challenge (<see cref="Begin"/>).
/// 2. The page gives it to the QloudOS desktop, which answers with a code.
/// 3. The app trades the code for the person's access token, and asks QloudOS
///    who the person is (<see cref="Complete"/>).
/// </summary>
public class QloudosSignIn
{
    // QloudOS's own access tokens last ten minutes. A session never lasts
    // longer, so somebody who loses the app is out within that time. The page
    // signs in again by itself, without the person noticing.
    private static readonly TimeSpan MaxSession = TimeSpan.FromMinutes(10);

    private readonly QloudosSettings _settings;
    private readonly HttpClient _http;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly ECDsa _key = ECDsa.Create();
    private readonly byte[] _secret = RandomNumberGenerator.GetBytes(32);
    private readonly ConcurrentDictionary<string, Session> _sessions = new();

    public QloudosSignIn(QloudosSettings settings, HttpClient http, TimeProvider time, ILogger logger)
    {
        (_settings, _http, _time, _logger) = (settings, http, time, logger);
        _key.ImportFromPem(File.ReadAllText(settings.KeyFile));
    }

    public string Desktop => _settings.Desktop;

    public SignInStart Begin()
    {
        var attempt = RandomText();
        return new SignInStart(attempt, Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(VerifierOf(attempt)))));
    }

    public async Task<Session> Complete(string attempt, string code, CancellationToken cancel)
    {
        try
        {
            var token = await Redeem(attempt, code, cancel);
            var person = await WhoIs(token.AccessToken, cancel);

            var now = _time.GetUtcNow();
            foreach (var old in _sessions.Values.Where(s => s.Expires <= now)) _sessions.TryRemove(old.Token, out _);

            var lifetime = TimeSpan.FromSeconds(Math.Clamp(token.ExpiresIn, 0, MaxSession.TotalSeconds));
            var session = new Session(RandomText(), person.Name, now + lifetime);
            _sessions[session.Token] = session;
            return session;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException ||
                                  (e is OperationCanceledException && !cancel.IsCancellationRequested))
        {
            _logger.LogError("Sign-in: QloudOS did not answer as expected: {Reason}", e.Message);
            throw new SignInException(502, "QloudOS could not be reached to sign you in.");
        }
    }

    /// <summary>Whether the request comes from somebody who is signed in.</summary>
    public bool IsSignedIn(HttpRequest request) =>
        AuthenticationHeaderValue.TryParse(request.Headers.Authorization, out var header)
        && header is { Scheme: "Bearer", Parameter: { } token }
        && _sessions.TryGetValue(token, out var session)
        && session.Expires > _time.GetUtcNow();

    // Trades the desktop's code for the person's access token. QloudOS takes a
    // code once, within a minute, and only from this app.
    private async Task<TokenAnswer> Redeem(string attempt, string code, CancellationToken cancel)
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["code_verifier"] = VerifierOf(attempt),
            ["redirect_uri"] = _settings.RedirectAddress,
            ["client_id"] = _settings.ClientId,
            ["client_assertion_type"] = "urn:ietf:params:oauth:client-assertion-type:jwt-bearer",
            ["client_assertion"] = ProofOfApp(),
        });
        using var response = await _http.PostAsync(_settings.TokenAddress, form, cancel);
        if (!response.IsSuccessStatusCode)
        {
            var error = (await response.Content.ReadFromJsonAsync<TokenError>(cancel))?.Error;
            _logger.LogWarning("Sign-in: the token was refused: {Status} {Error}", (int)response.StatusCode, error);
            throw error == "invalid_grant"
                ? new SignInException(401, "The sign-in ran out. Please open the app again.")
                : new SignInException(502, "QloudOS did not accept the app's sign-in.");
        }

        return await response.Content.ReadFromJsonAsync<TokenAnswer>(cancel) is { AccessToken.Length: > 0 } answer
            ? answer
            : throw new JsonException("no access token in the answer");
    }

    private async Task<Person> WhoIs(string accessToken, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, _settings.MeAddress);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await _http.SendAsync(request, cancel);
        if (!response.IsSuccessStatusCode)
        {
            var code = (await response.Content.ReadFromJsonAsync<Refusal>(cancel))?.Code;
            _logger.LogWarning("Sign-in: the person was refused: {Status} {Code}", (int)response.StatusCode, code);
            throw code == "app_not_granted"
                ? new SignInException(403, "You have not been given this app in QloudOS.")
                : new SignInException(502, "QloudOS did not say who you are.");
        }

        return await response.Content.ReadFromJsonAsync<Person>(cancel) is { Id.Length: > 0, Name: not null } person
            ? person
            : throw new JsonException("no person in the answer");
    }

    // The verifier proves that a code belongs to a sign-in this app started. It
    // is worked out again rather than stored, so nobody can fill the memory by
    // starting sign-ins, and it never leaves the server except to QloudOS.
    private string VerifierOf(string attempt) =>
        Base64Url.EncodeToString(HMACSHA256.HashData(_secret, Encoding.UTF8.GetBytes(attempt)));

    // A short-lived JWT, signed with the app's private key, that proves to
    // QloudOS that the request comes from this app.
    private string ProofOfApp()
    {
        var now = _time.GetUtcNow().ToUnixTimeSeconds();
        var content = Part(new { alg = "ES256", kid = _settings.KeyId, typ = "JWT" }) + "." + Part(new
        {
            iss = _settings.ClientId,
            sub = _settings.ClientId,
            aud = _settings.TokenAddress,
            iat = now,
            exp = now + 60,
            jti = RandomText(),
        });
        lock (_key) // one ECDsa object is not safe to use from several threads
        {
            var signature = _key.SignData(Encoding.ASCII.GetBytes(content), HashAlgorithmName.SHA256);
            return $"{content}.{Base64Url.EncodeToString(signature)}";
        }

        static string Part<T>(T value) => Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(value));
    }

    private static string RandomText() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    private record TokenAnswer(
        [property: JsonPropertyName("access_token")] string AccessToken,
        [property: JsonPropertyName("expires_in")] double ExpiresIn);

    private record TokenError(string? Error);

    private record Refusal(string? Code);

    private record Person(string Id, string Name);
}
