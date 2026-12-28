using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace TodoApp.Tests;

public class ApiTests
{
    // Each step runs in order against the same server. SignInTests and FilesTests have the rest.
    [Fact]
    public async Task Api()
    {
        (string Name, string Method, string Path, string Body, int WantStatus, string WantBody)[] steps =
        [
            ("page is served", "GET", "/", "", 200, "<title>Todo</title>"),
            ("script is served", "GET", "/app.js", "", 200, "fetchSignedIn("),
            ("style is served", "GET", "/style.css", "", 200, "body {"),
            ("list starts empty", "GET", "/api/todos", "", 200, "[]"),
            ("add", "POST", "/api/todos", """{"title":" milk "}""", 201, """{"id":1,"title":"milk","done":false,"files":[]}"""),
            ("add blank title", "POST", "/api/todos", """{"title":"  "}""", 400, "title is required"),
            ("add without title", "POST", "/api/todos", "{}", 400, "title is required"),
            ("add bad JSON", "POST", "/api/todos", "nope", 400, "invalid JSON"),
            ("add empty body", "POST", "/api/todos", "", 400, "invalid JSON"),
            ("mark done", "PUT", "/api/todos/1", """{"done":true}""", 200, "\"done\":true"),
            ("mark unknown", "PUT", "/api/todos/99", """{"done":true}""", 404, "not found"),
            ("mark bad id", "PUT", "/api/todos/abc", """{"done":true}""", 400, "must be a number"),
            ("mark bad JSON", "PUT", "/api/todos/1", "nope", 400, "invalid JSON"),
            ("list has the item", "GET", "/api/todos", "", 200, """[{"id":1,"title":"milk","done":true,"files":[]}]"""),
            ("files need QloudOS", "POST", "/api/todos/1/files", """{"fileId":"7319"}""", 404, ""),
            ("delete bad id", "DELETE", "/api/todos/abc", "", 400, "must be a number"),
            ("delete", "DELETE", "/api/todos/1", "", 204, ""),
            ("delete again", "DELETE", "/api/todos/1", "", 404, "not found"),
            ("list is empty again", "GET", "/api/todos", "", 200, "[]"),
        ];

        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(app => app.UseSetting("sign-in", "off"));
        using var client = factory.CreateClient();

        foreach (var step in steps)
        {
            using var request = new HttpRequestMessage(new HttpMethod(step.Method), step.Path)
            {
                Content = new StringContent(step.Body),
            };
            using var response = await client.SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();

            Assert.True(step.WantStatus == (int)response.StatusCode,
                $"{step.Name}: status = {(int)response.StatusCode}, want {step.WantStatus}");
            Assert.True(body.Contains(step.WantBody),
                $"{step.Name}: body = {body}, want it to contain {step.WantBody}");
        }
    }
}
