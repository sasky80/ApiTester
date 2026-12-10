using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reactive;
using System.Threading.Tasks;
using ApiTester.Extensions;
using ApiTester.Models;
using ApiTester.Services;
using ReactiveUI;

namespace ApiTester.ViewModels;

public partial class MainWindowViewModel
{
    private const string Direct = "Direct URL";
    public string[] Environments { get; } = [Direct, "Dev", "Test"];

    private string _environment = Direct;
    public string SelectedEnvironment
    {
        get => _environment;
        set
        {
            if (value == null || value == _environment) return;
            var oldTarget = TryResolve();
            this.RaiseAndSetIfChanged(ref _environment, value);
            InvalidateResponse();
            OnTargetChanged(oldTarget);
        }
    }

    private string _devBase = "", _testBase = "";
    private string _devInput = "", _testInput = "";
    public string DevBaseUrlInput
    {
        get => _devInput;
        set { this.RaiseAndSetIfChanged(ref _devInput, value); ProfileSaveStatus = ""; }
    }
    public string TestBaseUrlInput
    {
        get => _testInput;
        set { this.RaiseAndSetIfChanged(ref _testInput, value); ProfileSaveStatus = ""; }
    }

    private Uri? TryResolve()
    {
        try { return ResolveTarget(); }
        catch (FormatException) { return null; }
    }

    private Uri ResolveTarget() => RequestWorkspace.Resolve(Url, SelectedEnvironment switch
    {
        "Dev" => _devBase,
        "Test" => _testBase,
        _ => ""
    });

    public string TargetDisplay
    {
        get
        {
            if (TryResolve() is not { } target) return "No valid target";
            var direct = !Url.TrimStart().StartsWith('/') &&
                         !Url.TrimStart().StartsWith(RequestWorkspace.BaseUrlToken, StringComparison.Ordinal);
            return $"{(direct ? Direct : SelectedEnvironment)} → {RequestWorkspace.HistoryTarget(target)}";
        }
    }

    private void OnTargetChanged(Uri? before)
    {
        var after = TryResolve();
        if (before != after) InvalidateResponse();
        ResetEntraForTarget(after);
        if (before != null && (after == null ||
            !string.Equals(RequestWorkspace.HistoryTarget(before), RequestWorkspace.HistoryTarget(after),
            StringComparison.OrdinalIgnoreCase)))
        {
            // Do not silently carry credentials between origins. Unrecognized custom headers
            // and secrets in manually entered URLs/bodies still need review by the operator.
            var sensitive = Headers.Where(h => IsSensitiveHeader(h.Name ?? "")).ToArray();
            if (sensitive.Length > 0 || !string.IsNullOrEmpty(BearerToken) ||
                !string.IsNullOrEmpty(ApiKey) || !string.IsNullOrEmpty(BasicPassword) ||
                !string.IsNullOrEmpty(BasicUsername))
            {
                foreach (var header in sensitive) Headers.Remove(header);
                ResetAuthentication();
                CopyStatusMessage = "Target changed. Previous credentials were cleared.";
            }
        }
        this.RaisePropertyChanged(nameof(TargetDisplay));
    }

    internal void LoadWorkspace()
    {
        var settings = RequestWorkspace.Read();
        ApplyWorkspace(settings);
        if (!string.IsNullOrWhiteSpace(settings.CollectionFolder))
            _ = OpenCollectionFolderAsync(settings.CollectionFolder, remember: false);
    }

    internal void ApplyWorkspace(RequestWorkspace.Settings settings)
    {
        _rememberedEntra = settings.Entra;
        if (_rememberedEntra is { } entra)
        {
            EntraTenantId = entra.TenantId.ToString();
            EntraClientId = entra.ClientId.ToString();
            EntraScopes = string.Join(" ", entra.Scopes ?? []);
        }
        _devBase = DevBaseUrlInput = settings.Dev ?? "";
        _testBase = TestBaseUrlInput = settings.Test ?? "";
        RecentFiles.Clear();
        foreach (var path in (settings.RecentFiles ?? []).Where(Path.IsPathFullyQualified).Distinct().Take(12))
            RecentFiles.Add(new(Path.GetFileName(path), path));
        this.RaisePropertyChanged(nameof(TargetDisplay));
    }

    private string _profileSaveStatus = "";
    public string ProfileSaveStatus
    {
        get => _profileSaveStatus;
        private set => this.RaiseAndSetIfChanged(ref _profileSaveStatus, value);
    }

    private void SaveProfiles()
    {
        ValidationStatus = "";
        ProfileSaveStatus = "";
        try
        {
            var dev = string.IsNullOrWhiteSpace(DevBaseUrlInput) ? "" :
                RequestWorkspace.ParseBase(DevBaseUrlInput).AbsoluteUri;
            var test = string.IsNullOrWhiteSpace(TestBaseUrlInput) ? "" :
                RequestWorkspace.ParseBase(TestBaseUrlInput).AbsoluteUri;
            SaveWorkspaceSettings(dev, test);
            var before = TryResolve();
            _devBase = dev;
            _testBase = test;
            ProfileSaveStatus = "Environments saved.";
            OnTargetChanged(before);
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
        {
            ValidationStatus = ex is FormatException ? ex.Message : "Could not save local environment settings.";
        }
    }

    internal Action<RequestWorkspace.Settings> WriteWorkspaceSettings { get; set; } = RequestWorkspace.Save;

    private void SaveWorkspaceSettings(string dev, string test) =>
        WriteWorkspaceSettings(new(dev, test, RecentFiles.Select(x => x.Path).ToArray(), _rememberedEntra, _collection?.Root));

    public ObservableCollection<RecentFile> RecentFiles { get; } = [];
    private void RememberFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        var old = RecentFiles.FirstOrDefault(x => x.Path == path);
        if (old != null) RecentFiles.Remove(old);
        RecentFiles.Insert(0, new(Path.GetFileName(path), path));
        if (RecentFiles.Count > 12) RecentFiles.RemoveAt(RecentFiles.Count - 1);
        try { SaveWorkspaceSettings(_devBase, _testBase); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { ValidationStatus = "Request file is available, but the recent files list could not be saved."; }
    }

    private async Task OpenRecentFileAsync(RecentFile file)
    {
        ValidationStatus = "";
        try
        {
            if (_persistenceService is not PersistenceService store) return;
            var data = await store.LoadPathAsync(file.Path);
            if (data == null) { ValidationStatus = "The file doesn't contain a request."; return; }
            FromPersistentDataModel(data);
            RememberFile(file.Path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Newtonsoft.Json.JsonException)
        {
            ValidationStatus = "Could not open that request file. It may have moved or contain invalid JSON.";
        }
    }

    public ObservableCollection<RecentRequest> RecentRequests { get; } = [];
    private void RememberRequest(Uri target)
    {
        RecentRequests.Insert(0, new($"{DateTime.Now:HH:mm:ss} · {HttpMethod} · {RequestWorkspace.HistoryTarget(target)}{target.AbsolutePath}",
            ToPersistentDataModel(), SelectedEnvironment));
        if (RecentRequests.Count > 15) RecentRequests.RemoveAt(RecentRequests.Count - 1);
    }

    private string _curlText = "";
    public string CurlText
    {
        get => _curlText;
        set => this.RaiseAndSetIfChanged(ref _curlText, value);
    }

    internal bool ImportCurl(string command)
    {
        ValidationStatus = "";
        try
        {
            var parsed = CurlImport.Parse(command);
            FromPersistentDataModel(new()
            {
                HttpMethod = parsed.Method, Url = parsed.Url, RequestBody = parsed.Body,
                ContentType = parsed.ContentType, Headers = parsed.Headers.ToList()
            });
            if (parsed.Bearer != null) { BearerToken = parsed.Bearer; AuthScheme = "Bearer"; }
            else if (parsed.User != null)
            { BasicUsername = parsed.User; BasicPassword = parsed.Password!; AuthScheme = "Basic"; }
            CurlText = "";
            CopyStatusMessage = "cURL imported. Review the request and press Send when ready.";
            return true;
        }
        catch (FormatException ex) { ValidationStatus = ex.Message; return false; }
    }

    private bool _isSending, _isBatch;
    public bool IsSending
    {
        get => _isSending;
        private set { this.RaiseAndSetIfChanged(ref _isSending, value); this.RaisePropertyChanged(nameof(CanSend)); }
    }
    public bool CanSend => !IsSending;
    public bool IsBatch
    {
        get => _isBatch;
        private set => this.RaiseAndSetIfChanged(ref _isBatch, value);
    }

    private int _responseRevision;
    private void InvalidateResponse()
    {
        lock (HttpRequestResults)
        {
            _responseRevision++;
            SelectedResult = null;
            foreach (var oldResult in HttpRequestResults)
                oldResult.HttpResponseMessage?.Dispose();
            HttpRequestResults.Clear();
            IsBatch = false;
            ResponseSource = "";
        }
    }

    private string _responseSource = "";
    public string ResponseSource
    {
        get => _responseSource;
        private set => this.RaiseAndSetIfChanged(ref _responseSource, value);
    }

    private HttpRequestResult? _selectedResult;
    public HttpRequestResult? SelectedResult
    {
        get => _selectedResult;
        set
        {
            if (value == _selectedResult) return;
            this.RaiseAndSetIfChanged(ref _selectedResult, value);
            var raw = value?.ResponseContent ?? "";
            var response = value?.HttpResponseMessage;
            ResponseRaw = raw;
            var type = response?.Content.Headers.ContentType?.MediaType;
            if (ContentTypeHelper.IsJson(type) && TryFormatResponseJson(raw, out var json))
                ResponseBody = json;
            else if (ContentTypeHelper.IsXml(type) && _formatterService.TryFormatXml(raw, out var xml))
                ResponseBody = xml;
            else
                ResponseBody = raw;
            ResponseHeaders = response == null ? "" : string.Join("\n", response.Headers
                .Concat(response.Content.Headers).Concat(response.TrailingHeaders)
                .SelectMany(h => h.Value.Select(v => $"{h.Key}: {v}")));
            this.RaisePropertyChanged(nameof(ResponseSummary));
            this.RaisePropertyChanged(nameof(HasResponse));
        }
    }
    private static bool TryFormatResponseJson(string raw, out string formatted)
    {
        formatted = raw;
        try
        {
            using var json = System.Text.Json.JsonDocument.Parse(raw);
            formatted = System.Text.Json.JsonSerializer.Serialize(json.RootElement,
                new System.Text.Json.JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                });
            return true;
        }
        catch (System.Text.Json.JsonException) { return false; }
    }

    public bool HasResponse => SelectedResult != null;
    public string ResponseSummary => SelectedResult is { } result
        ? result.ResponseCode == 0 ? $"#{result.RequestNumber} · Request failed"
        : $"#{result.RequestNumber} · {result.ResponseCode} {result.HttpResponseMessage?.ReasonPhrase} · {result.RequestDuration.TotalMilliseconds:F0} ms"
        : "";

    private string _responseRaw = "", _responseBody = "", _responseHeaders = "";
    public string ResponseRaw
    {
        get => _responseRaw;
        private set => this.RaiseAndSetIfChanged(ref _responseRaw, value);
    }
    public string ResponseBody
    {
        get => _responseBody;
        private set => this.RaiseAndSetIfChanged(ref _responseBody, value);
    }
    public string ResponseHeaders
    {
        get => _responseHeaders;
        private set => this.RaiseAndSetIfChanged(ref _responseHeaders, value);
    }

    public ReactiveCommand<Unit, Unit> BatchCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> SaveProfilesCommand { get; private set; } = null!;
    public ReactiveCommand<RecentRequest, Unit> OpenRecentCommand { get; private set; } = null!;
    public ReactiveCommand<RecentFile, Unit> OpenRecentFileCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> ClearHistoryCommand { get; private set; } = null!;

    private void InitializeWorkspaceCommands()
    {
        BatchCommand = ReactiveCommand.CreateFromTask(SendRequestsInParallel);
        SaveProfilesCommand = ReactiveCommand.Create(SaveProfiles);
        OpenRecentCommand = ReactiveCommand.Create<RecentRequest>(item =>
        {
            ValidationStatus = "";
            SelectedEnvironment = item.Environment;
            FromPersistentDataModel(item.Data);
            CopyStatusMessage = "Request restored for editing. Check the target and add credentials before sending.";
        });
        OpenRecentFileCommand = ReactiveCommand.CreateFromTask<RecentFile>(OpenRecentFileAsync);
        ClearHistoryCommand = ReactiveCommand.Create(() => { RecentRequests.Clear(); });
    }
}


public sealed record RecentFile(string Name, string Path);

public sealed class RecentRequest
{
    public string Label { get; }
    internal HttpRequestPersistentDataModel Data { get; }
    internal string Environment { get; }

    internal RecentRequest(string label, HttpRequestPersistentDataModel data, string environment)
    {
        Label = label;
        Data = data;
        Environment = environment;
    }
}
