# Todo

A very small web application in .NET: a JSON API and a plain HTML/CSS/JS page,
served by one program. It uses only ASP.NET Core, with no other packages
(the tests use xUnit).

It is made to run on a QloudOS server. People open it in the QloudOS desktop,
which signs them in. Everybody who is signed in shares one list.

## Run

Needs the .NET 10 SDK.

```bash
dotnet run --project TodoApp -- --sign-in off
```

Then open <http://localhost:8080>.

`--sign-in off` is for your own computer, which has no QloudOS desktop to sign
you in. The app then accepts connections from that computer only. Without it,
the app needs the settings below and stops if one is missing.

The app uses port 8080, or the port in the `PORT` environment variable if that is set.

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

## Sign-in

1. The page asks the QloudOS desktop, which shows it in a frame, for a code.
2. The app trades the code for the person's access token, and proves with its
   own private key that it is this app.
3. The app asks QloudOS who the person is and gives the page a session.
4. The page sends the session with every request. It lasts ten minutes at most,
   and then the page signs in again by itself.

The app keeps no access token, and the page uses no cookies or browser storage.

A QloudOS server sets these environment variables for the app:

| Variable | What it is |
| --- | --- |
| `QLOUDOS_DOMAIN` | The company's domain |
| `QLOUDOS_APP_ADDRESS` | The app's own address |
| `QLOUDOS_APP_ID` or `QLOUDOS_CLIENT_ID` | Which app this is |
| `QLOUDOS_APP_KEY_ID` | The name of the app's key |
| `QLOUDOS_APP_KEY_FILE` | The file with the app's private key |
| `QLOUDOS_QONNECTOR_URL`, `QLOUDOS_AUTH_URL` | Optional: QloudOS's API and sign-in service, if not at their usual addresses |

## Files

| File | What it does |
| --- | --- |
| `TodoApp/Program.cs` | Starts the server and defines the routes |
| `TodoApp/TodoStore.cs` | Keeps the todos in memory |
| `TodoApp/QloudosSignIn.cs` | Signs people in and remembers who is signed in |
| `TodoApp/QloudosSettings.cs` | Reads the sign-in settings |
| `TodoApp/web/` | The page: `index.html`, `style.css`, `app.js`, and `signin.js` for the sign-in |
| `TodoApp.Tests/ApiTests.cs` | Tests the API |
| `TodoApp.Tests/SignInTests.cs` | Tests the sign-in, with `FakeQloudos.cs` in place of QloudOS |

The `web` folder is built into the program, so restart it after changing those files.
Todos are kept in memory only, so they are lost when the program stops.

## API

Every request needs the header `Authorization: Bearer <session>`, and gets 401 without it.

| Method | Path | Body |
| --- | --- | --- |
| GET | `/api/todos` | |
| POST | `/api/todos` | `{"title": "Buy milk"}` |
| PUT | `/api/todos/{id}` | `{"done": true}` |
| DELETE | `/api/todos/{id}` | |
