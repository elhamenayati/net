# Todo

A very small web application in .NET: a JSON API and a plain HTML/CSS/JS page,
served by one program. It uses only ASP.NET Core, with no other packages
(the tests use xUnit).

## Run

Needs the .NET 10 SDK.

```bash
dotnet run --project TodoApp
```

Then open <http://localhost:8080>.

The app accepts connections from other machines, which hosting platforms need.
It uses port 8080, or the port in the `PORT` environment variable if that is set.
To allow only your own computer:
`dotnet run --project TodoApp -- --urls http://localhost:8080`.

## Test

```bash
dotnet test
```

## Publish

```bash
dotnet publish TodoApp -c Release -o out
```

Then start it with `dotnet out/TodoApp.dll`. That machine needs only the
ASP.NET Core 10 runtime, not the SDK.

## Files

| File | What it does |
| --- | --- |
| `TodoApp/Program.cs` | Starts the server and defines the routes |
| `TodoApp/TodoStore.cs` | Keeps the todos in memory |
| `TodoApp/web/` | The page: `index.html`, `style.css`, `app.js` |
| `TodoApp.Tests/ApiTests.cs` | Tests the API |

The `web` folder is built into the program, so restart it after changing those files.
Todos are kept in memory only, so they are lost when the program stops.

## API

| Method | Path | Body |
| --- | --- | --- |
| GET | `/api/todos` | |
| POST | `/api/todos` | `{"title": "Buy milk"}` |
| PUT | `/api/todos/{id}` | `{"done": true}` |
| DELETE | `/api/todos/{id}` | |
