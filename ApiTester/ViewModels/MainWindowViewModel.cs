namespace ApiTester.ViewModels
{
    using System;
    using System.Collections.ObjectModel;
    using System.Collections.Generic;
    using System.Linq;
    using System.Net.Http;
    using System.Reactive;
    using System.Threading;
    using System.Threading.Tasks;
    using ApiTester.Builders;
    using ApiTester.Models;
    using ApiTester.Extensions;
    using Newtonsoft.Json;
    using ReactiveUI;
    using ApiTester.Services;
    using ApiTester.Views;
    using System.ComponentModel;
    using System.Collections.Specialized;
    using Avalonia.Controls.ApplicationLifetimes;
    using Microsoft.Extensions.DependencyInjection;

    public partial class MainWindowViewModel : ViewModelBase
    {
        private readonly IPersistenceService _persistenceService;
        private readonly IFormatterService _formatterService;
        private readonly IServiceProvider _serviceProvider;
        private readonly HttpClient _httpClient;

        // Constants for content types
        private const string ContentTypeJson = "application/json";
        private const string ContentTypeXml = "application/xml";
        private const string ContentTypeText = "text/plain";
        private const string ContentTypeNone = "None";

        public ObservableCollection<string> HttpMethods { get; } = new ObservableCollection<string> { "GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS" };

        private string _selectedHttpMethod = "GET";
        public string HttpMethod
        {
            get => _selectedHttpMethod;
            set
            {
                if (string.IsNullOrWhiteSpace(value)) return;
                if (!HttpMethods.Contains(value)) HttpMethods.Add(value);
                this.RaiseAndSetIfChanged(ref _selectedHttpMethod, value);
            }
        }

        private string _selectedContentType = ContentTypeJson;
        public string ContentType
        {
            get => _selectedContentType;
            set
            {
                this.RaiseAndSetIfChanged(ref _selectedContentType, value);
                UpdateContentTypeHeader();
                NotifyContentTypeChanged();
            }
        }

        public bool AppJsonEnabled
        {
            get => _selectedContentType == ContentTypeJson;
            set
            {
                if (value)
                {
                    this.RaiseAndSetIfChanged(ref _selectedContentType, ContentTypeJson);
                    UpdateContentTypeHeader();
                    NotifyContentTypeChanged();
                }
            }
        }

        public bool NoneEnabled
        {
            get => string.Equals(_selectedContentType, ContentTypeNone, StringComparison.OrdinalIgnoreCase);
            set
            {
                if (value)
                {
                    this.RaiseAndSetIfChanged(ref _selectedContentType, ContentTypeNone);
                    UpdateContentTypeHeader();
                    NotifyContentTypeChanged();
                }
            }
        }

        public bool AppXmlEnabled
        {
            get => _selectedContentType == ContentTypeXml;
            set
            {
                if (value)
                {
                    this.RaiseAndSetIfChanged(ref _selectedContentType, ContentTypeXml);
                    UpdateContentTypeHeader();
                    NotifyContentTypeChanged();
                }
            }
        }

        public bool TextPlainEnabled
        {
            get => _selectedContentType == ContentTypeText;
            set
            {
                if (value)
                {
                    this.RaiseAndSetIfChanged(ref _selectedContentType, ContentTypeText);
                    UpdateContentTypeHeader();
                    NotifyContentTypeChanged();
                }
            }
        }

        private void NotifyContentTypeChanged()
        {
            // Derived boolean properties need explicit notifications
            this.RaisePropertyChanged(nameof(AppJsonEnabled));
            this.RaisePropertyChanged(nameof(AppXmlEnabled));
            this.RaisePropertyChanged(nameof(TextPlainEnabled));
            this.RaisePropertyChanged(nameof(NoneEnabled));
            // Other is true when ContentType is not one of the knowns
            var isOther = !(
                string.Equals(ContentType, ContentTypeJson, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ContentType, ContentTypeXml, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ContentType, ContentTypeText, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ContentType, ContentTypeNone, StringComparison.OrdinalIgnoreCase)
            );

            // Update backing field without invoking the setter to avoid recursion
            this.RaiseAndSetIfChanged(ref _otherEnabled, isOther, nameof(OtherEnabled));
        }

        private string _url = "";
        public string Url
        {
            get => _url;
            set
            {
                var oldTarget = TryResolve();
                this.RaiseAndSetIfChanged(ref _url, value ?? "");
                OnTargetChanged(oldTarget);
            }
        }

        private string _requestBody = string.Empty;
        public string RequestBody
        {
            get => _requestBody;
            set => this.RaiseAndSetIfChanged(ref _requestBody, value);
        }

        private string _validationStatus = string.Empty;
        public string ValidationStatus
        {
            get => _validationStatus;
            set => this.RaiseAndSetIfChanged(ref _validationStatus, value);
        }

        private string _copyStatusMessage = string.Empty;
        public string CopyStatusMessage
        {
            get => _copyStatusMessage;
            set => this.RaiseAndSetIfChanged(ref _copyStatusMessage, value);
        }

        private int _messageCount = 1;
        public int MessageCount
        {
            get => _messageCount;
            set => this.RaiseAndSetIfChanged(ref _messageCount, value);
        }

        private bool _sendInParallel;
        public bool SendInParallel
        {
            get => _sendInParallel;
            set => this.RaiseAndSetIfChanged(ref _sendInParallel, value);
        }

        private int _numberOfThreads = 1;
        public int NumberOfThreads
        {
            get => _numberOfThreads;
            set => this.RaiseAndSetIfChanged(ref _numberOfThreads, value);
        }

        public ReactiveCommand<Unit, Unit> SendCommand { get; }
        public ReactiveCommand<Unit, Unit> FormatCommand { get; }
        public ReactiveCommand<Unit, Unit> CopyAsCurlCommand { get; }
        public ReactiveCommand<Unit, Unit> CopyAsPowerShellCommand { get; }
        public ReactiveCommand<Unit, Unit> SaveCommand { get; }

        public ReactiveCommand<HttpRequestResult, Unit> ShowDetailsCommand { get; }


        public ReactiveCommand<Unit, Unit> LoadCommand { get; }

        public ObservableCollection<HttpRequestResult> HttpRequestResults { get; }

        public ObservableCollection<string> ApiKeyLocations { get; } = new ObservableCollection<string> { "Header", "Query" };

        public ObservableCollection<HeaderEntry> Headers { get; } = new();
        private HeaderEntry? _selectedHeader;
        public HeaderEntry? SelectedHeader
        {
            get => _selectedHeader;
            set
            {
                this.RaiseAndSetIfChanged(ref _selectedHeader, value);
                // cannot remove a fixed header (Content-Type when present)
                CanRemoveHeader = _selectedHeader != null && !_selectedHeader.IsFixed;
                CanClearHeaders = Headers.Count > 0 && Headers.Any(h => !h.IsFixed);
            }
        }

        public ReactiveCommand<Unit, Unit> AddHeaderRowCommand { get; }
        public ReactiveCommand<Unit, Unit> RemoveHeaderRowCommand { get; }
        public ReactiveCommand<Unit, Unit> ClearHeadersCommand { get; }

        private string _headersValidationMessage = string.Empty;
        public string HeadersValidationMessage
        {
            get => _headersValidationMessage;
            set => this.RaiseAndSetIfChanged(ref _headersValidationMessage, value);
        }

        private string _customContentType = string.Empty;
        public string CustomContentType
        {
            get => _customContentType;
            set
            {
                this.RaiseAndSetIfChanged(ref _customContentType, value);
                // If Other is selected, update ContentType to match manual entry
                if (OtherEnabled)
                {
                    ContentType = value;
                }
            }
        }

        private bool _otherEnabled;
        public bool OtherEnabled
        {
            get => _otherEnabled;
            set
            {
                this.RaiseAndSetIfChanged(ref _otherEnabled, value);
                if (value)
                {
                    // activate other: set ContentType to the custom value (or empty) so the predefined radio buttons become false
                    ContentType = string.IsNullOrWhiteSpace(CustomContentType) ? string.Empty : CustomContentType;
                }
            }
        }

        private bool _canRemoveHeader;
        public bool CanRemoveHeader
        {
            get => _canRemoveHeader;
            set => this.RaiseAndSetIfChanged(ref _canRemoveHeader, value);
        }

        private bool _canClearHeaders = true;
        public bool CanClearHeaders
        {
            get => _canClearHeaders;
            set => this.RaiseAndSetIfChanged(ref _canClearHeaders, value);
        }

        public MainWindowViewModel(IPersistenceService persistenceService, IFormatterService formatterService, IServiceProvider serviceProvider, HttpClient httpClient)
        {
            SendCommand = ReactiveCommand.CreateFromTask(SendSingleAsync);
            FormatCommand = ReactiveCommand.Create(Format);
            HttpRequestResults = new ObservableCollection<HttpRequestResult>();
            SaveCommand = ReactiveCommand.CreateFromTask(SaveAsync);
            LoadCommand = ReactiveCommand.CreateFromTask(LoadAsync);

            ShowDetailsCommand = ReactiveCommand.CreateFromTask<HttpRequestResult>(ShowDetailsAsync);
            CopyAsCurlCommand = ReactiveCommand.CreateFromTask(CopyAsCurlAsync);
            CopyAsPowerShellCommand = ReactiveCommand.CreateFromTask(CopyAsPowerShellAsync);
            _persistenceService = persistenceService;
            _formatterService = formatterService;
            _serviceProvider = serviceProvider;
            _httpClient = httpClient;

            // Initialize headers: add Content-Type only when a content type is selected
            if (Headers.Count == 0 && !string.Equals(ContentType, ContentTypeNone, StringComparison.OrdinalIgnoreCase))
            {
                Headers.Add(new HeaderEntry { Name = "Content-Type", Value = ContentType, IsFixed = true });
            }

            UpdateContentTypeHeader();
            AttachToFirstHeader();

            AddHeaderRowCommand = ReactiveCommand.Create(() => Headers.Add(new HeaderEntry()));
            RemoveHeaderRowCommand = ReactiveCommand.Create(RemoveSelectedHeader);
            ClearHeadersCommand = ReactiveCommand.Create(ClearHeaders);

            Headers.CollectionChanged += Headers_CollectionChanged;
            InitializeWorkspaceCommands();
            InitializeEntraCommands();
        }

        private Task CopyAsCurlAsync() => CopyRequestAsync(RequestExporter.CurlAsync, "Copied curl (bash/zsh) to clipboard");

        private Task CopyAsPowerShellAsync() => CopyRequestAsync(RequestExporter.PowerShellAsync, "Copied PowerShell snippet to clipboard");

        private async Task CopyRequestAsync(Func<HttpRequestMessage, Task<string>> export, string successMessage)
        {
            ValidationStatus = string.Empty;
            try
            {
                using var request = CaptureRequest()();
                await CopyToClipboardAsync(await export(request), AuthScheme == EntraScheme
                    ? successMessage + " (without the Entra token)." : successMessage);
            }
            catch (Exception ex)
            {
                ValidationStatus = $"Could not copy request: {ex.Message}";
            }
        }

        // Snapshot editable values once so queued requests and exports use a consistent request.
        private Func<HttpRequestMessage> CaptureRequest(Uri? target = null)
        {
            var url = (target ?? ResolveTarget()).AbsoluteUri;
            var method = HttpMethod;
            var contentType = ContentType;
            var body = RequestBody;
            var headers = Headers.Select(h => new HeaderEntry { Name = h.Name, Value = h.Value }).ToArray();
            var authScheme = AuthScheme == EntraScheme ? "None" : AuthScheme;
            var basicUser = BasicUsername;
            var basicPass = BasicPassword;
            var bearer = BearerToken;
            var apiKey = ApiKey;
            var apiKeyLocation = ApiKeyLocation;
            var apiKeyName = ApiKeyName;
            return () => MessageBuilder.BuildRequest(url, method, contentType, body, headers,
                authScheme, basicUser, basicPass, bearer, apiKey, apiKeyLocation, apiKeyName);
        }

        // Authentication
        private string _authScheme = "None"; // None, Basic, Bearer, ApiKey
        public string AuthScheme
        {
            get => _authScheme;
            set => this.RaiseAndSetIfChanged(ref _authScheme, value);
        }

        // Basic
        private string _basicUsername = string.Empty;
        public string BasicUsername
        {
            get => _basicUsername;
            set => this.RaiseAndSetIfChanged(ref _basicUsername, value);
        }

        private string _basicPassword = string.Empty;
        public string BasicPassword
        {
            get => _basicPassword;
            set => this.RaiseAndSetIfChanged(ref _basicPassword, value);
        }

        // Bearer
        private string _bearerToken = string.Empty;
        public string BearerToken
        {
            get => _bearerToken;
            set => this.RaiseAndSetIfChanged(ref _bearerToken, value);
        }

        // ApiKey
        private string _apiKey = string.Empty;
        public string ApiKey
        {
            get => _apiKey;
            set => this.RaiseAndSetIfChanged(ref _apiKey, value);
        }

        private string _apiKeyLocation = "Header"; // Header or Query
        public string ApiKeyLocation
        {
            get => _apiKeyLocation;
            set => this.RaiseAndSetIfChanged(ref _apiKeyLocation, value);
        }

        private string _apiKeyName = "X-API-KEY";
        public string ApiKeyName
        {
            get => _apiKeyName;
            set => this.RaiseAndSetIfChanged(ref _apiKeyName, value);
        }

        private void UpdateContentTypeHeader()
        {
            // If 'None' is selected, remove any Content-Type header rows
            if (string.Equals(ContentType, ContentTypeNone, StringComparison.OrdinalIgnoreCase))
            {
                var existing = Headers.FirstOrDefault(h => string.Equals(h.Name, "Content-Type", StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    Headers.Remove(existing);
                }
            }
            else
            {
                // Ensure first row exists and represents Content-Type
                var first = Headers.FirstOrDefault();
                if (first == null || !string.Equals(first.Name, "Content-Type", StringComparison.OrdinalIgnoreCase))
                {
                    // If a Content-Type exists elsewhere, move it to the front
                    var existing = Headers.FirstOrDefault(h => string.Equals(h.Name, "Content-Type", StringComparison.OrdinalIgnoreCase));
                    if (existing != null)
                    {
                        Headers.Remove(existing);
                        existing.Value = ContentType;
                        existing.IsFixed = true;
                        Headers.Insert(0, existing);
                    }
                    else
                    {
                        Headers.Insert(0, new HeaderEntry { Name = "Content-Type", Value = ContentType, IsFixed = true });
                    }
                }
                else
                {
                    first.Name = "Content-Type";
                    first.Value = ContentType;
                    first.IsFixed = true;
                }
            }

            // Cannot remove fixed headers (the Content-Type when present)
            CanRemoveHeader = SelectedHeader != null && !_selectedHeader?.IsFixed == true;
            CanClearHeaders = Headers.Any(h => !h.IsFixed);

            // Ensure we are listening to first header changes
            AttachToFirstHeader();
        }

        private void Headers_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            ValidateHeaders();
            AttachToFirstHeader();
        }

        private HeaderEntry? _observedFirstHeader;

        private void AttachToFirstHeader()
        {
            try
            {
                if (_observedFirstHeader != null)
                {
                    _observedFirstHeader.PropertyChanged -= FirstHeader_PropertyChanged;
                    _observedFirstHeader = null;
                }

                var first = Headers.FirstOrDefault();
                if (first != null)
                {
                    _observedFirstHeader = first;
                    _observedFirstHeader.PropertyChanged += FirstHeader_PropertyChanged;
                }
            }
            catch
            {
                // swallow any subscription errors
            }
        }

        private void FirstHeader_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (sender is not HeaderEntry hdr) return;

            if (string.Equals(e.PropertyName, nameof(HeaderEntry.Value), StringComparison.OrdinalIgnoreCase))
            {
                // Only react if this is the Content-Type row
                if (string.Equals(hdr.Name, "Content-Type", StringComparison.OrdinalIgnoreCase))
                {
                    // Avoid recursion: only update if different
                    if (!string.Equals(ContentType, hdr.Value, StringComparison.Ordinal))
                    {
                        var newCt = hdr.Value ?? string.Empty;
                        ContentType = newCt;

                        // If the new content-type is not one of the known types, ensure Other is enabled and CustomContentType shows it
                        var isKnown = string.Equals(newCt, "application/json", StringComparison.OrdinalIgnoreCase)
                                      || string.Equals(newCt, "application/xml", StringComparison.OrdinalIgnoreCase)
                                      || string.Equals(newCt, "text/plain", StringComparison.OrdinalIgnoreCase);

                        if (!isKnown)
                        {
                            // set backing field to avoid re-entering the OtherEnabled setter
                            this.RaiseAndSetIfChanged(ref _otherEnabled, true);
                            CustomContentType = newCt;
                            this.RaisePropertyChanged(nameof(OtherEnabled));
                        }
                    }
                }
            }
            else if (string.Equals(e.PropertyName, nameof(HeaderEntry.Name), StringComparison.OrdinalIgnoreCase))
            {
                // Ensure the first header keeps the Content-Type name
                if (hdr.IsFixed && hdr == Headers.FirstOrDefault())
                {
                    if (!string.Equals(hdr.Name, "Content-Type", StringComparison.OrdinalIgnoreCase))
                    {
                        hdr.Name = "Content-Type";
                    }
                }
            }
        }

        private void RemoveSelectedHeader()
        {
            if (SelectedHeader is { IsFixed: false })
            {
                Headers.Remove(SelectedHeader);
            }

            if (Headers.Count == 0)
            {
                Headers.Add(new HeaderEntry());
            }

            ValidateHeaders();
            UpdateContentTypeHeader();
        }

        private void ClearHeaders()
        {
            // Keep the first Content-Type row, remove others
            var contentTypeRow = Headers.FirstOrDefault();
            Headers.Clear();
            if (contentTypeRow != null)
            {
                Headers.Add(new HeaderEntry { Name = "Content-Type", Value = ContentType });
            }
            else
            {
                Headers.Add(new HeaderEntry { Name = "Content-Type", Value = ContentType });
            }

            ValidateHeaders();
            UpdateContentTypeHeader();
        }

        private void ValidateHeaders()
        {
            // Duplicate name check (case-insensitive), ignoring empty names
            var duplicates = Headers
                .Where(h => !string.IsNullOrWhiteSpace(h.Name))
                .GroupBy(h => h.Name.Trim(), StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key)
                .ToList();

            HeadersValidationMessage = duplicates.Count > 0
                ? $"Duplicate header name(s): {string.Join(", ", duplicates)}"
                : string.Empty;
        }

        internal Task SendSingleAsync() => SendAsync(1, 1, false);

        public Task SendRequestsInParallel() =>
            SendAsync(MessageCount, SendInParallel ? NumberOfThreads : 1, MessageCount > 1);

        private async Task SendAsync(int messageCount, int concurrency, bool batch)
        {
            if (IsSending) return;
            ValidationStatus = "";
            if (messageCount is < 1 or > 1000 || concurrency is < 1 or > 100)
            {
                ValidationStatus = "Use 1–1,000 requests and 1–100 simultaneous requests.";
                return;
            }

            IsSending = true;
            try
            {
                Func<HttpRequestMessage> buildRequest;
                try
                {
                    var target = ResolveTarget();
                    buildRequest = CaptureRequest(target);
                    if (AuthScheme == EntraScheme) buildRequest = await WithEntraTokenAsync(target, buildRequest);
                    using var validation = buildRequest();
                    RememberRequest(target);
                }
                catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException)
                {
                    ValidationStatus = $"Request not sent: {ex.Message}";
                    return;
                }

                SelectedResult = null;
                foreach (var oldResult in HttpRequestResults)
                    oldResult.HttpResponseMessage?.Dispose();
                HttpRequestResults.Clear();
                IsBatch = batch;

                using var semaphore = new SemaphoreSlim(Math.Min(concurrency, messageCount));
                var tasks = Enumerable.Range(1, messageCount).Select(async number =>
                {
                    await semaphore.WaitAsync();
                    try
                    {
                        HttpRequestResult result;
                        try { result = await SendHttpRequestAsync(number, buildRequest); }
                        catch (Exception ex)
                        {
                            result = new HttpRequestResult
                            {
                                RequestNumber = number, ResponseCode = 0, ResponseContent = ex.Message
                            };
                        }
                        lock (HttpRequestResults)
                        {
                            HttpRequestResults.Add(result);
                            if (SelectedResult == null) SelectedResult = result;
                        }
                    }
                    finally { semaphore.Release(); }
                });
                await Task.WhenAll(tasks);
            }
            finally { IsSending = false; }
        }

        private async Task<HttpRequestResult> SendHttpRequestAsync(int requestNumber, Func<HttpRequestMessage> buildRequest)
        {
            using var request = buildRequest();
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            var response = await _httpClient.SendAsync(request);
            stopwatch.Stop();
            try
            {
                return new HttpRequestResult
                {
                    RequestNumber = requestNumber,
                    ResponseCode = (int)response.StatusCode,
                    ResponseContent = await response.Content.ReadAsStringAsync(),
                    RequestDuration = stopwatch.Elapsed,
                    HttpResponseMessage = response
                };
            }
            catch
            {
                response.Dispose();
                throw;
            }
        }

        private void Format()
        {
            _ = TryFormatRequestBody();
        }

        private bool TryFormatRequestBody()
        {
            ValidationStatus = string.Empty;

            if (string.IsNullOrWhiteSpace(RequestBody))
            {
                return true;
            }

            try
            {
                RequestBody = ContentTypeHelper.IsJson(ContentType)
                    ? _formatterService.FormatJson(RequestBody)
                    : ContentTypeHelper.IsXml(ContentType)
                        ? _formatterService.FormatXml(RequestBody)
                        : RequestBody;
                return true;
            }
            catch (JsonReaderException ex)
            {
                ValidationStatus = $"Request body is not valid JSON: {ex.Message}";
            }
            catch (System.Xml.XmlException ex)
            {
                ValidationStatus = $"Request body is not valid XML: {ex.Message}";
            }
            catch (Exception ex)
            {
                ValidationStatus = $"Formatting failed: {ex.Message}";
            }

            return false;
        }

        private static readonly HashSet<string> SensitiveHeaderNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "Authorization", "Proxy-Authorization", "Cookie", "Cookie2", "Set-Cookie",
            "X-API-Key", "API-Key", "ApiKey", "X-Auth-Token", "X-Access-Token", "X-Api-Token",
            "Ocp-Apim-Subscription-Key", "X-Amz-Security-Token"
        };

        private bool IsSensitiveHeader(string name)
        {
            var normalized = name.Trim();
            return SensitiveHeaderNames.Contains(normalized) ||
                (string.Equals(ApiKeyLocation, "Header", StringComparison.OrdinalIgnoreCase) &&
                 !string.IsNullOrWhiteSpace(ApiKeyName) &&
                 string.Equals(normalized, ApiKeyName.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        private HttpRequestPersistentDataModel ToPersistentDataModel()
        {
            return new HttpRequestPersistentDataModel
            {
                HttpMethod = HttpMethod,
                Url = Url,
                MessageCount = MessageCount,
                SendInParallel = SendInParallel,
                UseEntraOAuth = AuthScheme == EntraScheme,
                NumberOfThreads = NumberOfThreads,
                RequestBody = RequestBody,
                ContentType = ContentType,
                Headers = Headers.Where(h => !string.IsNullOrWhiteSpace(h.Name) && !IsSensitiveHeader(h.Name))
                    .Select(h => new SerializableHeader { Name = h.Name, Value = h.Value }).ToList()
            };
        }

        private void ResetAuthentication()
        {
            BasicUsername = BasicPassword = BearerToken = ApiKey = string.Empty;
            ApiKeyName = "X-API-KEY";
            ApiKeyLocation = "Header";
            AuthScheme = "None";
        }

        private void FromPersistentDataModel(HttpRequestPersistentDataModel data)
        {
            DetachCollectionDocument();
            ResetAuthentication();
            Headers.Clear();
            HttpMethod = string.IsNullOrWhiteSpace(data.HttpMethod) ? "GET" : data.HttpMethod;
            Url = data.Url;
            MessageCount = Math.Max(1, data.MessageCount);
            SendInParallel = data.SendInParallel;
            NumberOfThreads = Math.Max(1, data.NumberOfThreads);
            RequestBody = data.RequestBody ?? "";
            if (data.UseEntraOAuth) AuthScheme = EntraScheme;
            var savedHeaders = data.Headers ?? new List<SerializableHeader>();
            var savedContentType = savedHeaders.FirstOrDefault(h => string.Equals(h.Name, "Content-Type", StringComparison.OrdinalIgnoreCase));
            var contentType = data.ContentType ?? savedContentType?.Value ??
                (data.AppJsonEnabled ? ContentTypeJson : data.AppXmlEnabled ? ContentTypeXml :
                    data.TextPlainEnabled ? ContentTypeText : ContentTypeNone);
            ContentType = string.IsNullOrWhiteSpace(contentType) ? ContentTypeNone : contentType;
            foreach (var h in savedHeaders.Where(h => !string.Equals(h.Name, "Content-Type", StringComparison.OrdinalIgnoreCase)))
                Headers.Add(new HeaderEntry { Name = h.Name, Value = h.Value });

            CustomContentType = OtherEnabled ? ContentType : string.Empty;
            ValidateHeaders();
        }

        internal async Task SaveAsync()
        {
            ValidationStatus = "";
            try
            {
                await _persistenceService.SaveAsync(ToPersistentDataModel());
                if (_persistenceService is PersistenceService store) RememberFile(store.LastLocalPath);
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or JsonException)
            { ValidationStatus = "Could not save the request file."; }
        }

        internal async Task LoadAsync()
        {
            ValidationStatus = "";
            try
            {
                var data = await _persistenceService.LoadAsync();
                if (data == null) return;
                FromPersistentDataModel(data);
                if (_persistenceService is PersistenceService store) RememberFile(store.LastLocalPath);
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or JsonException)
            { ValidationStatus = "Could not open the request file."; }
        }

        private async Task ShowDetailsAsync(HttpRequestResult httpRequestResults)
        {

            var details = new HttpRequestResultWindow();

            var viewModel = _serviceProvider.GetRequiredService<HttpRequestResultViewModel>();

            await viewModel.SetDetails(httpRequestResults);

            details.DataContext = viewModel;

            details.Show();
        }

        private async Task CopyToClipboardAsync(string text, string successMessage)
        {
            try
            {
                var lifetime = Avalonia.Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
                var mainWindow = lifetime?.MainWindow;
                var clipboard = mainWindow?.Clipboard;
                if (clipboard != null)
                {
                    await clipboard.SetTextAsync(text);
                    CopyStatusMessage = successMessage;
                    // Clear message after a short delay
                    _ = Task.Run(async () =>
                    {
                        await Task.Delay(3000);
                        CopyStatusMessage = string.Empty;
                    });
                }
            }
            catch
            {
                // ignore clipboard errors
            }
        }
    }
}
