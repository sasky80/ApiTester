# ApiTester

ApiTester is a small Avalonia desktop application for crafting and sending HTTP requests. It provides a straightforward way to build requests, add headers and authentication, send requests, view responses, and persist request configurations.

![App screenshot](doc/app.png)

## What it does

- Build HTTP requests (method, URL, body).
- Add, remove, and persist headers.
- Select and apply authentication (None, Basic, Bearer, API key).
- Send requests and view responses.
- Copy the current request as a curl command or PowerShell snippet.
- Save and load request configurations to/from JSON files.

## Where to look in the source

- Main UI: `Views/MainWindow.axaml`
- View model + behavior: `ViewModels/MainWindowViewModel.cs`
- Request builder (applies headers & auth): `Builders/MessageBuilder.cs`
- Models: `Models/HeaderEntry.cs`, `Models/SerializableHeader.cs`, `Models/HttpRequestPersistentDataModel.cs`
- Services: `Services/PersistenceService.cs`, `Services/FormatterService.cs`

## Build & run

Install a [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). Both the desktop app and tests target .NET 10 LTS.

From the repository root:

```bash
dotnet build ApiTester.sln
dotnet test ApiTester.sln
dotnet run --project ApiTester/ApiTester.csproj
```

To publish a framework-dependent Release build (requires the .NET 10 runtime on the target machine):

```bash
dotnet publish ApiTester/ApiTester.csproj -c Release
```

## Usage notes

- Headers: add rows and set name/value pairs; Content-Type is handled by the headers panel.
- Authentication: choose a scheme and provide credentials/tokens before sending.
- Copy actions: use the File/Tools menu or keyboard shortcuts to copy as curl or PowerShell.
- Authentication:
  - Choose a scheme, fill the fields and click `Send`.
  - Basic auth uses `Authorization: Basic <base64(user:pass)>`.
  - Bearer uses `Authorization: Bearer <token>`.
  - ApiKey by default adds a header named `X-API-KEY`; change the name in the `API Key` panel if you need a different header or query parameter name.

## Request fidelity and exports

- Send uses the body exactly as entered (UTF-8 unless Content-Type declares a different supported charset). Use **Format** explicitly if you want to format JSON or XML. A batch snapshots the current request, and only runs concurrently when **Send in parallel** is enabled.
- Both clipboard exports use the same request builder as Send. The cURL command targets bash/zsh; use the PowerShell export in PowerShell instead. The exports include the authentication attached to the request and may contain secrets.
- The app shows redirect responses directly, without following them or carrying cookies between requests.

## Security

Request files do not store values entered in the authentication pane. Saving also omits well-known credential headers (such as Authorization, Cookie and X-API-Key) and the configured API key header. Loading a request resets the previous authentication pane. Review files before sharing: the URL, body and other custom headers are saved as entered, and older files may already contain credentials.

## Next steps / Improvements

If you'd like any of these implemented, tell me which one and I will add it.

Generated from the current workspace on October 19, 2025. Use this README as a quick reference while developing and testing the app.
Made with copilot

## License

This project is licensed under the MIT License — see the `LICENSE` file in the repository root for details.
