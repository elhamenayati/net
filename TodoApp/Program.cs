// A very small web application: a JSON API plus a plain HTML/CSS/JS page,
// both served by the same program.
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.FileProviders;
using TodoApp;

var builder = WebApplication.CreateBuilder(args);

// An address given with --urls (or ASPNETCORE_URLS) is used as it is.
if (string.IsNullOrEmpty(builder.Configuration["urls"]))
{
    // Hosting platforms often choose the port and pass it in PORT.
    var port = Environment.GetEnvironmentVariable("PORT");
    if (string.IsNullOrEmpty(port)) port = "8080";

    // "*" means "all addresses". With localhost here, a hosting platform's
    // proxy could not reach the app.
    builder.WebHost.UseUrls($"http://*:{port}");
}

// Request bodies are 1 MB at most.
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 1 << 20);

// Without this, every request writes several lines to the log.
builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);

var app = builder.Build();
var store = new TodoStore();

// UI
var files = new FileServerOptions
{
    FileProvider = new EmbeddedFileProvider(typeof(TodoStore).Assembly, "TodoApp.web"),
};
// Browsers check for a newer file each time, so a new version shows up at once.
files.StaticFileOptions.OnPrepareResponse = file => file.Context.Response.Headers.CacheControl = "no-cache";
app.UseFileServer(files);

// API
app.MapGet("/api/todos", () => store.List());

app.MapPost("/api/todos", async (HttpRequest request) =>
{
    var input = await ReadJson<NewTodo>(request);
    if (input is null) return Error(400, "invalid JSON");

    var title = input.Title?.Trim();
    if (string.IsNullOrEmpty(title)) return Error(400, "title is required");

    return Results.Json(store.Add(title), statusCode: 201);
});

app.MapPut("/api/todos/{id}", async (string id, HttpRequest request) =>
{
    if (ParseId(id) is not long todoId) return Error(400, "id must be a number");

    var input = await ReadJson<TodoChange>(request);
    if (input is null) return Error(400, "invalid JSON");

    return store.SetDone(todoId, input.Done) is Todo todo ? Results.Json(todo) : Error(404, "todo not found");
});

app.MapDelete("/api/todos/{id}", (string id) =>
{
    if (ParseId(id) is not long todoId) return Error(400, "id must be a number");

    return store.Delete(todoId) ? Results.NoContent() : Error(404, "todo not found");
});

app.Run();

static long? ParseId(string id) =>
    long.TryParse(id, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) ? value : null;

// Reads the request body as JSON. Returns null if it is not valid or too large.
// ASP.NET Core can do this by itself, but its error responses have no
// {"error": ...} body, which the page needs to show a message.
static async Task<T?> ReadJson<T>(HttpRequest request) where T : class
{
    try
    {
        return await JsonSerializer.DeserializeAsync<T>(
            request.Body, JsonSerializerOptions.Web, request.HttpContext.RequestAborted);
    }
    catch (Exception e) when (e is JsonException or BadHttpRequestException)
    {
        return null;
    }
}

static IResult Error(int status, string message) =>
    Results.Json(new { error = message }, statusCode: status);

record NewTodo(string? Title);

record TodoChange(bool Done);
