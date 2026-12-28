using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace TodoApp.Tests;

/// <summary>
/// Stands in for QloudOS in the tests: its desktop, which gives out codes, its
/// sign-in service, which checks them, and /v1/me, which says who somebody is.
/// </summary>
public sealed class FakeQloudos : IAsyncDisposable
{
    public const string AppAddress = "https://todo.apps.example.test";

    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly Dictionary<string, string> _challenges = [];
    private readonly HashSet<string> _proofsSeen = [];
    private readonly WebApplication _server;

    public string KeyFile { get; } = Path.GetTempFileName();
    public string Address => _server.Urls.Single();

    /// <summary>How long the access tokens last, in seconds.</summary>
    public int ExpiresIn { get; set; } = 600;

    /// <summary>What /v1/me refuses everybody with, or null to say who they are.</summary>
    public string? Refusal { get; set; }

    /// <summary>What was wrong with the last request for a token.</summary>
    public string? Problem { get; private set; }

    private FakeQloudos()
    {
        File.WriteAllText(KeyFile, _key.ExportPkcs8PrivateKeyPem());
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        _server = builder.Build();

        _server.MapPost("/oauth2/token", async (HttpRequest request) =>
        {
            var form = await request.ReadFormAsync();
            Problem = ProblemWithApp(form["client_id"]!, form["client_assertion_type"]!, form["client_assertion"]!);
            if (Problem is not null) return Results.Json(new { error = "invalid_client" }, statusCode: 401);

            Problem = ProblemWithCode(form);
            return Problem is not null
                ? Results.Json(new { error = "invalid_grant" }, statusCode: 400)
                : Results.Json(new { access_token = "token-of-ada", expires_in = ExpiresIn, token_type = "bearer" });
        });

        _server.MapGet("/v1/me", (HttpRequest request) =>
        {
            if (request.Headers.Authorization != "Bearer token-of-ada") return Results.Json(new { code = "token_invalid" }, statusCode: 401);
            if (Refusal is not null) return Results.Json(new { code = Refusal, message = "No." }, statusCode: 403);
            return Results.Json(new { id = "42", name = "Ada", email = "ada@example.test", username = "ada", appPermissions = Array.Empty<string>() });
        });
    }

    public static async Task<FakeQloudos> Start()
    {
        var qloudos = new FakeQloudos();
        await qloudos._server.StartAsync();
        return qloudos;
    }

    /// <summary>What the desktop does when the page asks it for a code.</summary>
    public string CodeFor(string challenge)
    {
        var code = Guid.NewGuid().ToString("N");
        _challenges[code] = challenge;
        return code;
    }

    private string? ProblemWithApp(string clientId, string type, string proof)
    {
        if (clientId != "app-todo-net") return "client_id";
        if (type != "urn:ietf:params:oauth:client-assertion-type:jwt-bearer") return "client_assertion_type";

        var parts = proof.Split('.');
        if (parts.Length != 3) return "not a JWT";
        if (!_key.VerifyData(Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"), Base64Url.DecodeFromChars(parts[2]), HashAlgorithmName.SHA256)) return "signature";

        var header = JsonDocument.Parse(Base64Url.DecodeFromChars(parts[0])).RootElement;
        if (header.GetProperty("alg").GetString() != "ES256") return "alg";
        if (header.GetProperty("kid").GetString() != "key-1") return "kid";

        var claims = JsonDocument.Parse(Base64Url.DecodeFromChars(parts[1])).RootElement;
        if (claims.GetProperty("iss").GetString() != clientId || claims.GetProperty("sub").GetString() != clientId) return "iss or sub";
        if (claims.GetProperty("aud").GetString() != $"{Address}/oauth2/token") return "aud";
        var left = claims.GetProperty("exp").GetInt64() - DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (left is < 1 or > 60) return "exp";
        return _proofsSeen.Add(claims.GetProperty("jti").GetString()!) ? null : "jti used twice";
    }

    private string? ProblemWithCode(IFormCollection form)
    {
        if (form["grant_type"] != "authorization_code") return "grant_type";
        if (form["redirect_uri"] != $"{AppAddress}/qloudos/callback") return "redirect_uri";
        if (!_challenges.Remove(form["code"]!, out var challenge)) return "code unknown or used";
        var verifier = form["code_verifier"].ToString();
        return Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))) == challenge ? null : "code_verifier";
    }

    public async ValueTask DisposeAsync()
    {
        await _server.DisposeAsync();
        File.Delete(KeyFile);
        _key.Dispose();
    }
}
