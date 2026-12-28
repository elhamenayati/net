using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace TodoApp.Tests;

public class SignInTests : QloudosTest
{
    [Theory]
    [InlineData("GET", "/api/todos")]
    [InlineData("POST", "/api/todos")]
    [InlineData("PUT", "/api/todos/1")]
    [InlineData("DELETE", "/api/todos/1")]
    public async Task Todos_need_a_signed_in_person(string method, string path)
    {
        foreach (var authorization in new[] { null, "Bearer", "Bearer made-up", "Basic made-up" })
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), path) { Content = new StringContent("""{"title":"x"}""") };
            if (authorization is not null) request.Headers.TryAddWithoutValidation("Authorization", authorization);
            using var response = await Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Contains("please sign in", await response.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task Page_names_the_desktop_and_only_the_desktop_may_frame_it()
    {
        using var page = await Client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Equal("frame-ancestors https://app.example.test", page.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("""{"desktop":"https://app.example.test"}""", await Client.GetStringAsync("/session"));
    }

    [Fact]
    public async Task Signed_in_person_can_use_the_todos()
    {
        using var response = await SignIn();
        Assert.True(response.StatusCode == HttpStatusCode.OK, Qloudos.Problem);
        var session = await response.Content.ReadFromJsonAsync<SessionAnswer>();
        Assert.Equal("Ada", session!.Name);

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.Token);
        using var added = await Client.PostAsJsonAsync("/api/todos", new { title = "milk" });
        Assert.Equal(HttpStatusCode.Created, added.StatusCode);
        Assert.Equal("""[{"id":1,"title":"milk","done":false,"files":[]}]""", await Client.GetStringAsync("/api/todos"));
    }

    [Fact]
    public async Task Code_works_once()
    {
        var start = await Begin();
        var code = Qloudos.CodeFor(start.Challenge);
        using var first = await Complete(start.Attempt, code);
        using var second = await Complete(start.Attempt, code);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, second.StatusCode);
    }

    [Fact]
    public async Task Code_of_another_sign_in_is_refused()
    {
        var mine = await Begin();
        var other = await Begin();
        using var response = await Complete(mine.Attempt, Qloudos.CodeFor(other.Challenge));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("code_verifier", Qloudos.Problem);
    }

    [Fact]
    public async Task Person_without_the_app_is_refused()
    {
        Qloudos.Refusal = "app_not_granted";
        using var response = await SignIn();
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("not been given this app", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Session_ends_when_the_access_token_does()
    {
        Qloudos.ExpiresIn = 0;
        using var response = await SignIn();
        var session = await response.Content.ReadFromJsonAsync<SessionAnswer>();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session!.Token);
        using var list = await Client.GetAsync("/api/todos");
        Assert.Equal(HttpStatusCode.Unauthorized, list.StatusCode);
    }

    [Fact]
    public async Task Unreachable_QloudOS_is_an_error_and_not_a_session()
    {
        var start = await Begin();
        await Qloudos.DisposeAsync();
        using var response = await Complete(start.Attempt, "code");
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
    }

    [Fact]
    public void App_does_not_start_without_its_sign_in_settings()
    {
        using var factory = new WebApplicationFactory<Program>();
        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.Contains("QLOUDOS_DOMAIN is not set", error.ToString());
    }
}
