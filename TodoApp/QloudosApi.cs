using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace TodoApp;

/// <summary>A group or a colleague in the Communicator. Type is "group" or "person".</summary>
public record ChatDestination(string Type, string Id, string Name);

/// <summary>Something QloudOS did not do, with the HTTP status and message for the page.</summary>
public class QloudosException(int status, string message) : Exception(message)
{
    public int Status => status;
}

/// <summary>
/// Reads files and writes in the Communicator as the signed-in person. QloudOS
/// decides at every call what that person may do.
/// </summary>
public partial class QloudosApi(QloudosSettings settings, HttpClient http, ILogger logger)
{
    /// <summary>Whether the text can be an id in QloudOS. Only then may it go into an address.</summary>
    public static bool IsId(string? text) => text is not null && IdPattern().IsMatch(text);

    /// <summary>Reads a file's name. Throws if the person may not open the file.</summary>
    public async Task<TodoFile> GetFile(Session person, string id, CancellationToken cancel)
    {
        const string denied = "You may not open this file.";
        var file = await Call<FileAnswer>(person, HttpMethod.Get, $"/files/{id}", null, denied, "QloudOS did not answer.", cancel);
        if (file.Sealed) throw new QloudosException(403, denied);
        return new TodoFile(id, string.IsNullOrWhiteSpace(file.Title) ? file.Filename : file.Title);
    }

    /// <summary>Where the person may write: their groups first, then colleagues, at most 20 of each.</summary>
    public async Task<List<ChatDestination>> ListDestinations(Session person, string search, CancellationToken cancel)
    {
        var pages = await Task.WhenAll(new[] { "group", "person" }.Select(type => Call<DestinationsAnswer>(
            person, HttpMethod.Get, $"/chat/destinations?type={type}&perPage=20&search={Uri.EscapeDataString(search)}", null,
            "You may not use the Communicator.", "QloudOS did not answer.", cancel)));
        return [.. pages.SelectMany(page => page.Data)];
    }

    /// <summary>Sends a file as the person. QloudOS also lets the people there open it and share it on.</summary>
    public async Task SendFile(Session person, string type, string id, string fileId, string? text, CancellationToken cancel)
    {
        object to = type == "group" ? new { type, groupId = id } : new { type, userId = id };
        await Call<MessageAnswer>(
            person, HttpMethod.Post, "/chat/messages", new { to, text, files = new[] { fileId } },
            "You may not share this file.",
            "QloudOS did not answer. Please look in the Communicator before you send the file again.", cancel);
    }

    private async Task<T> Call<T>(
        Session person, HttpMethod method, string path, object? body, string denied, string noAnswer, CancellationToken cancel)
    {
        try
        {
            using var request = new HttpRequestMessage(method, settings.ApiAddress + path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", person.AccessToken);
            if (body is not null)
            {
                request.Content = new StringContent(JsonSerializer.Serialize(body, WithoutNulls), Encoding.UTF8, "application/json");
            }

            using var response = await http.SendAsync(request, cancel);
            if (response.IsSuccessStatusCode)
            {
                return await response.Content.ReadFromJsonAsync<T>(cancel) ?? throw new JsonException("the answer is empty");
            }

            var status = (int)response.StatusCode;
            var code = (await response.Content.ReadFromJsonAsync<Refusal>(cancel))?.Code;
            logger.LogWarning("QloudOS refused {Method} {Path}: {Status} {Code}", method, path.Split('?')[0], status, code);
            throw Refused(status, code, denied);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException ||
                                  (e is OperationCanceledException && !cancel.IsCancellationRequested))
        {
            logger.LogError("QloudOS did not answer {Method} {Path} as expected: {Reason}", method, path.Split('?')[0], e.Message);
            throw new QloudosException(502, noAnswer);
        }
    }

    private static QloudosException Refused(int status, string? code, string denied) => (status, code) switch
    {
        (401, _) => new(401, "please sign in"),
        (_, "scope_not_approved") => new(403, "An administrator has not approved this for the app yet."),
        (_, "app_not_granted") => new(403, "You have not been given this app in QloudOS."),
        (_, "chat_recipient_not_reached") => new(403, "You cannot write there. Please choose somebody else."),
        (_, "chat_unavailable") => new(503, "The Communicator is not available. Nothing was sent."),
        (_, "read_budget_exhausted" or "write_budget_exhausted") => new(429, "You have used up what apps may do for you today."),
        (429, _) => new(429, "Too many requests. Please wait a minute."),
        (403 or 404, _) => new(403, denied),
        _ => new(502, "QloudOS did not accept this."),
    };

    private static readonly JsonSerializerOptions WithoutNulls = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    [GeneratedRegex(@"\A[1-9][0-9]{0,18}\z")]
    private static partial Regex IdPattern();

    private record FileAnswer(string Title, string Filename, bool Sealed);

    private record DestinationsAnswer(List<ChatDestination> Data);

    private record MessageAnswer(string Id);

    private record Refusal(string? Code);
}
