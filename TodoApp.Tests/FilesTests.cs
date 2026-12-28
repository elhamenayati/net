using System.Net.Http.Json;
using Xunit;

namespace TodoApp.Tests;

public class FilesTests : QloudosTest
{
    private const string WithQuote = """{"id":1,"title":"milk","done":false,"files":[{"id":"7319","name":"Quote"}]}""";

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        using var session = await SignIn();
        await Use(session);
        using var todo = await Client.PostAsJsonAsync("/api/todos", new { title = "milk" });
    }

    [Fact]
    public async Task File_is_attached_once_with_the_name_QloudOS_gives_and_can_be_removed()
    {
        await Expect("POST", "/api/todos/1/files", """{"fileId":"7319","name":"made up"}""", 201, WithQuote);
        await Expect("POST", "/api/todos/1/files", """{"fileId":"7319"}""", 201, WithQuote);
        await Expect("GET", "/api/todos", null, 200, $"[{WithQuote}]");
        await Expect("DELETE", "/api/todos/1/files/7319", null, 200, "\"files\":[]");
    }

    [Theory]
    [InlineData("/api/todos/1/files", """{"fileId":"404"}""", 403, "You may not open this file.")]
    [InlineData("/api/todos/1/files", """{"fileId":"8000"}""", 403, "You may not open this file.")] // sealed
    [InlineData("/api/todos/1/files", """{"fileId":"../me"}""", 400, "fileId is required")]
    [InlineData("/api/todos/1/files", """{"fileId":"7319\n"}""", 400, "fileId is required")]
    [InlineData("/api/todos/1/files", "nope", 400, "fileId is required")]
    [InlineData("/api/todos/9/files", """{"fileId":"7319"}""", 404, "todo not found")]
    [InlineData("/api/todos/x/files", """{"fileId":"7319"}""", 400, "must be a number")]
    public async Task File_that_cannot_be_attached_is_refused(string path, string body, int status, string message)
    {
        await Expect("POST", path, body, status, message);
        await Expect("GET", "/api/todos", null, 200, "\"files\":[]");
    }

    [Fact]
    public async Task Destinations_are_the_persons_groups_and_colleagues()
    {
        await Expect("GET", "/api/chat/destinations", null, 200,
            """[{"type":"group","id":"2001","name":"Sales"},{"type":"person","id":"1002","name":"Sam & Co"}]""");
        await Expect("GET", "/api/chat/destinations?search=sam%20%26", null, 200, """[{"type":"person","id":"1002","name":"Sam & Co"}]""");
        await Expect("GET", $"/api/chat/destinations?search={new string('x', 201)}", null, 400, "search is too long");
    }

    [Theory]
    [InlineData("""{"type":"group","id":"2001","text":" The quote. "}""", """{"to":{"type":"group","groupId":"2001"},"text":"The quote.","files":["7319"]}""")]
    [InlineData("""{"type":"person","id":"1002","text":"  "}""", """{"to":{"type":"person","userId":"1002"},"files":["7319"]}""")]
    public async Task File_is_sent_in_the_Communicator_as_the_person(string body, string sent)
    {
        await Expect("POST", "/api/todos/1/files", """{"fileId":"7319"}""", 201, WithQuote);
        await Expect("POST", "/api/todos/1/files/7319/share", body, 204, "");
        Assert.Equal([sent], Qloudos.Messages);
    }

    [Theory]
    [InlineData("""{"type":"group"}""", 400, "choose a group or a person")]
    [InlineData("""{"type":"mail","id":"2001"}""", 400, "choose a group or a person")]
    [InlineData("""{"type":"group","id":"all"}""", 400, "choose a group or a person")]
    [InlineData("""{"type":"group","id":"9999"}""", 403, "You cannot write there.")]
    public async Task File_is_not_sent_to_a_wrong_place(string body, int status, string message)
    {
        await Expect("POST", "/api/todos/1/files", """{"fileId":"7319"}""", 201, WithQuote);
        await Expect("POST", "/api/todos/1/files/7319/share", body, status, message);
        Assert.Empty(Qloudos.Messages);
    }

    [Fact]
    public async Task Only_a_file_of_the_todo_can_be_shared()
    {
        await Expect("POST", "/api/todos/1/files/7319/share", """{"type":"group","id":"2001"}""", 404, "file not found");
        Assert.Empty(Qloudos.Messages);
    }

    [Theory]
    [InlineData(403, "forbidden", 403, "You may not share this file.")]
    [InlineData(403, "scope_not_approved", 403, "An administrator has not approved this")]
    [InlineData(503, "chat_unavailable", 503, "Nothing was sent.")]
    [InlineData(429, "write_budget_exhausted", 429, "used up")]
    [InlineData(401, "token_invalid", 401, "please sign in")]
    [InlineData(500, "internal", 502, "QloudOS did not accept this.")]
    public async Task Refusal_of_QloudOS_is_explained(int status, string code, int wantStatus, string message)
    {
        await Expect("POST", "/api/todos/1/files", """{"fileId":"7319"}""", 201, WithQuote);
        Qloudos.ApiRefusal = (status, code);
        await Expect("POST", "/api/todos/1/files/7319/share", """{"type":"group","id":"2001"}""", wantStatus, message);
    }

    [Fact]
    public async Task Lost_answer_says_to_look_before_sending_again()
    {
        await Expect("POST", "/api/todos/1/files", """{"fileId":"7319"}""", 201, WithQuote);
        await Qloudos.DisposeAsync();
        await Expect("POST", "/api/todos/1/files/7319/share", """{"type":"group","id":"2001"}""", 502, "look in the Communicator before");
    }

    [Theory]
    [InlineData("POST", "/api/todos/1/files")]
    [InlineData("DELETE", "/api/todos/1/files/7319")]
    [InlineData("GET", "/api/chat/destinations")]
    [InlineData("POST", "/api/todos/1/files/7319/share")]
    public async Task Files_need_a_signed_in_person(string method, string path)
    {
        Client.DefaultRequestHeaders.Authorization = null;
        await Expect(method, path, "{}", 401, "please sign in");
    }

    [Fact]
    public async Task Access_token_never_reaches_the_page()
    {
        using var response = await SignIn();
        Assert.DoesNotContain("token-of-ada", await response.Content.ReadAsStringAsync());
    }

    private async Task Expect(string method, string path, string? body, int status, string text)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (body is not null) request.Content = new StringContent(body);
        using var response = await Client.SendAsync(request);
        var answer = await response.Content.ReadAsStringAsync();
        Assert.True((int)response.StatusCode == status && answer.Contains(text), $"{method} {path}: {(int)response.StatusCode} {answer}");
    }
}
