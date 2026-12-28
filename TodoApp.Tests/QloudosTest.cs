using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace TodoApp.Tests;

/// <summary>Runs the app with FakeQloudos in place of QloudOS, for each test anew.</summary>
public abstract class QloudosTest : IAsyncLifetime
{
    private WebApplicationFactory<Program> _factory = null!;

    protected FakeQloudos Qloudos { get; private set; } = null!;
    protected HttpClient Client { get; private set; } = null!;

    public virtual async Task InitializeAsync()
    {
        Qloudos = await FakeQloudos.Start();
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(app => app
            .UseSetting("QLOUDOS_DOMAIN", "example.test")
            .UseSetting("QLOUDOS_AUTH_URL", Qloudos.Address)
            .UseSetting("QLOUDOS_QONNECTOR_URL", Qloudos.Address)
            .UseSetting("QLOUDOS_APP_ID", "todo-net")
            .UseSetting("QLOUDOS_APP_ADDRESS", FakeQloudos.AppAddress)
            .UseSetting("QLOUDOS_APP_KEY_ID", "key-1")
            .UseSetting("QLOUDOS_APP_KEY_FILE", Qloudos.KeyFile));
        Client = _factory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await Qloudos.DisposeAsync();
    }

    protected async Task<HttpResponseMessage> SignIn()
    {
        var start = await Begin();
        return await Complete(start.Attempt, Qloudos.CodeFor(start.Challenge));
    }

    /// <summary>Sends the session with every request from now on.</summary>
    protected async Task Use(HttpResponseMessage signedIn)
    {
        var session = await signedIn.Content.ReadFromJsonAsync<SessionAnswer>();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session!.Token);
    }

    protected async Task<StartAnswer> Begin()
    {
        using var response = await Client.PostAsync("/session/begin", null);
        return (await response.Content.ReadFromJsonAsync<StartAnswer>())!;
    }

    protected Task<HttpResponseMessage> Complete(string attempt, string code) =>
        Client.PostAsJsonAsync("/session/complete", new { attempt, code });

    protected record StartAnswer(string Attempt, string Challenge);

    protected record SessionAnswer(string Token, string Name);
}
