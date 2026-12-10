# ApiTester

ApiTester is a small Avalonia desktop application for crafting and sending HTTP requests. It provides a straightforward way to build requests, add headers and authentication, send requests, view responses, and persist request configurations.

## What it does

- Build HTTP requests (method, URL, body).
- Add, remove, and persist headers.
- Select and apply authentication (None, Basic, Bearer, API key).
- Read the response inline (formatted body, headers, raw decoded body and status/duration).
- Repeat the current request in **Run…** with an optional concurrency limit.
- Import cURL and export the current request to cURL or PowerShell.
- Save and load request JSON files. Reopen requests and saved files from **Recent requests**.
- Configure local Dev/Test base URLs for the same request.
- Browse and search Git-friendly collections, with one JSON file per request.
- Sign in to an Entra-protected API with delegated OAuth 2.0 in the system browser.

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

- The desktop layout gives the response more room. On narrow windows **Collections** opens a separate pane; opening a request returns to the editor. Standalone file actions are under **Collections → File**.
- **Send** issues one request. The **Body**, **Headers**, and **Raw** response tabs show the selected result; Raw is unformatted decoded text, not a byte-for-byte network capture. Responses show the method and destination at send time. Changing the request URL/method, loading a file, changing environment, or attempting a new send clears the previous result. **Run…** repeats the current request and adds a selectable results table for multiple calls. Only use it against an environment where you are authorized to run repeated requests.
- **Environments…** saves local, non-secret Dev/Test base URLs. Select a profile and use `/api/orders` or `{{baseUrl}}/api/orders`. A path is appended to the configured base, including any base path. Absolute URLs always go directly to their own origin regardless of the profile. The scheme, host, and port next to Send show the resolved destination. Switching origins clears Auth fields and known sensitive headers; double-check any credentials in custom headers, the URL, or body.
- **Import cURL…**, or paste a cURL command directly into the URL field. The importer fills the editor without making any calls, running a shell, or reading files. It handles a single HTTP URL, a method, inline headers or UTF-8 data, and Basic or Bearer auth. Options that cannot reliably be represented (such as shell substitutions, redirect policies, multiple bodies, or file uploads) are rejected instead of silently dropped.
- **Recent requests** keeps the last 15 sent configurations in memory until the app exits. It does not store response bodies or replay requests automatically. The **Saved files** tab remembers up to 12 explicitly opened/saved local paths across launches. Select an item and use **Open selected** (or double-click/Enter) to replace the editor.
- **Body** controls Content-Type and explicit formatting. **Auth** masks token/key/password values and supports Basic, Bearer, or an API key in a header or query parameter.

## Collections

Click **Collections → Open folder…** and select a local folder (it can live in your Git repository). **Save as new…** takes a relative name such as `Orders/List`; the app writes `Orders/List.request.json`. Subfolders appear in the tree. Search matches names and folder paths. Opening a request fills the editor without sending anything. **Update loaded** updates the open collection file and refuses to overwrite a file that has changed since it was opened. **Refresh** picks up changes from Git or another editor. Existing standalone JSON requests can be opened as files and then saved into a collection.

The folder and local environment settings are remembered on this machine. Only request files belong in Git. Share the folder using your usual Git workflow; ApiTester does not run Git commands or sync credentials.

## Microsoft Entra OAuth 2.0

1. Use a public desktop client app registration in your Microsoft Entra tenant, add the **Mobile and desktop applications** redirect URI `http://localhost`, and grant it the delegated API permission you need. See [Microsoft's desktop app registration guide](https://learn.microsoft.com/en-us/entra/identity-platform/scenario-desktop-app-registration). An administrator may need to grant consent.
2. In ApiTester set the HTTPS API URL or select your configured Dev/Test profile. Under **Auth → Entra OAuth**, fill in tenant ID, application/client ID, and the API's delegated scope (for example `api://<api-app-id>/access_as_user`). Separate multiple scopes with spaces.
3. Click **Sign in in browser…** and complete the Entra prompt. Then click **Send**. MSAL handles the authorization code flow with PKCE and tries silent renewal when needed. A different origin (scheme, host, or port) needs a new sign-in. Custom Host and Authorization headers are disallowed in Entra mode.

Tenant ID, client ID and scopes are local settings. The session tokens stay in memory and aren't copied by the request exporters. Saved requests only contain the opt-in flag for this mode, not the Entra configuration or tokens. **Clear local session** forgets the in-app session without logging out of the system browser. This supports delegated login in public-cloud Microsoft Entra; it is not a generic OAuth provider/client-credentials implementation.

## Request fidelity and exports

- Send uses the body exactly as entered (UTF-8 unless Content-Type declares a different supported charset). Use **Format** explicitly if you want to format JSON or XML. A batch snapshots the current request, and only runs concurrently when **Send in parallel** is enabled.
- Both clipboard exports use the same request builder as Send. The cURL command targets bash/zsh; use the PowerShell export in PowerShell instead. The exports include the authentication attached to the request and may contain secrets.
- The app shows redirect responses directly, without following them or carrying cookies between requests.

## Security

Request files do not store values entered in the authentication pane. Saving also omits well-known credential headers (such as Authorization, Cookie and X-API-Key) and the configured API key header. Loading a request resets the previous authentication pane. Review files before sharing: the URL, body and other custom headers are saved as entered, and older files may already contain credentials.

## License

This project is licensed under the MIT License — see the `LICENSE` file in the repository root for details.
