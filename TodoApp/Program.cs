// A very small web application: a JSON API plus a plain HTML/CSS/JS page,
// both served by the same program.
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.FileProviders;
using TodoApp;

var builder = WebApplication.CreateBuilder(args);

// People sign in with QloudOS. "--sign-in off" is for your own computer only.
var signInIsOff = builder.Configuration["sign-in"] == "off";

// An address given with --urls (or ASPNETCORE_URLS) is used as it is.
if (string.IsNullOrEmpty(builder.Configuration["urls"]))
{
    // Hosting platforms often choose the port and pass it in PORT.
    var port = Environment.GetEnvironmentVariable("PORT");
    if (string.IsNullOrEmpty(port)) port = "8080";

    // "*" means "all addresses". With localhost here, a hosting platform's
    // proxy could not reach the app. Without sign-in, nobody else may.
    var host = signInIsOff ? "localhost" : "*";
    builder.WebHost.UseUrls($"http://{host}:{port}");
}

// Request bodies are 1 MB at most.
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 1 << 20);

// Without this, every request writes several lines to the log.
builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);

var app = builder.Build();
var store = new TodoStore();
var signIn = signInIsOff ? null : new QloudosSignIn(
    QloudosSettings.Read(app.Configuration),
    new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
    {
        Timeout = TimeSpan.FromSeconds(10),
    },
    TimeProvider.System,
    app.Logger);

// UI
var files = new FileServerOptions
{
    FileProvider = new EmbeddedFileProvider(typeof(TodoStore).Assembly, "TodoApp.web"),
};
files.StaticFileOptions.OnPrepareResponse = file =>
{
    // Browsers check for a newer file each time, so a new version shows up at once.
    file.Context.Response.Headers.CacheControl = "no-cache";

    // Only the QloudOS desktop may show the page in a frame. Another site could
    // otherwise play the desktop and sign somebody in as another person.
    if (signIn is not null) file.Context.Response.Headers.ContentSecurityPolicy = $"frame-ancestors {signIn.Desktop}";
};
app.UseFileServer(files);

// Sign-in. "desktop" is null when sign-in is off.
app.MapGet("/session", () => Results.Json(new { desktop = signIn?.Desktop }));

if (signIn is not null)
{
    app.MapPost("/session/begin", () => signIn.Begin());

    app.MapPost("/session/complete", async (HttpRequest request) =>
    {
        var input = await ReadJson<SignInCode>(request);
        if (string.IsNullOrEmpty(input?.Attempt) || string.IsNullOrEmpty(input.Code)) return Error(400, "attempt and code are required");

        try
        {
            return Results.Json(await signIn.Complete(input.Attempt, input.Code, request.HttpContext.RequestAborted));
        }
        catch (SignInException e)
        {
            return Error(e.Status, e.Message);
        }
    });
}

// API. Everything in this group needs a signed-in person.
var api = app.MapGroup("/api");
if (signIn is not null)
{
    api.AddEndpointFilter(async (context, next) =>
        signIn.IsSignedIn(context.HttpContext.Request) ? await next(context) : Error(401, "please sign in"));
}

api.MapGet("/todos", () => store.List());

api.MapPost("/todos", async (HttpRequest request) =>
{
    var input = await ReadJson<NewTodo>(request);
    if (input is null) return Error(400, "invalid JSON");

    var title = input.Title?.Trim();
    if (string.IsNullOrEmpty(title)) return Error(400, "title is required");

    return Results.Json(store.Add(title), statusCode: 201);
});

api.MapPut("/todos/{id}", async (string id, HttpRequest request) =>
{
    if (ParseId(id) is not long todoId) return Error(400, "id must be a number");

    var input = await ReadJson<TodoChange>(request);
    if (input is null) return Error(400, "invalid JSON");

    return store.SetDone(todoId, input.Done) is Todo todo ? Results.Json(todo) : Error(404, "todo not found");
});

api.MapDelete("/todos/{id}", (string id) =>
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

record SignInCode(string? Attempt, string? Code);

record NewTodo(string? Title);

record TodoChange(bool Done);
