using ApiTester.Builders;
using ApiTester.Models;
using ApiTester.Services;
using ApiTester.ViewModels;
using ApiTester.Views;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

[assembly: AvaloniaTestApplication(typeof(ApiTester.Tests.TestAppBuilder))]
namespace ApiTester.Tests;

public class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions());
}

public class WorkspaceTests
{
    [Theory]
    [InlineData("/orders?state=open", "https://test.invalid/api/orders?state=open")]
    [InlineData("{{baseUrl}}/orders", "https://test.invalid/api/orders")]
    [InlineData("https://elsewhere.invalid/orders", "https://elsewhere.invalid/orders")]
    public void Resolve_actual_target_without_rewriting_absolute_urls(string value, string expected) =>
        Assert.Equal(expected, RequestWorkspace.Resolve(value, "https://test.invalid/api").AbsoluteUri);

    [Theory]
    [InlineData("//elsewhere.invalid/orders")]
    [InlineData("/\\elsewhere.invalid/orders")]
    [InlineData("{{baseUrl}}@elsewhere.invalid")]
    [InlineData("file:///etc/hosts")]
    [InlineData("https://user:password@test.invalid/orders")]
    public void Reject_unsuitable_targets(string value) =>
        Assert.Throws<FormatException>(() => RequestWorkspace.Resolve(value, "https://test.invalid"));

    [Fact]
    public async Task Switch_environment_updates_preview_and_discards_previous_credentials()
    {
        using var handler = new DemoHandler();
        using var client = new HttpClient(handler);
        var vm = Create(client);
        vm.ApplyWorkspace(new("https://dev.invalid/api", "https://test.invalid/api", []));
        vm.SelectedEnvironment = "Dev";
        vm.Url = "{{baseUrl}}/orders?internal=secret";
        vm.AuthScheme = "Bearer";
        vm.BearerToken = "dev-token";
        vm.Headers.Add(new HeaderEntry { Name = "Ocp-Apim-Subscription-Key", Value = "dev-key" });

        vm.SelectedEnvironment = "Test";
        Assert.Equal("Test → https://test.invalid", vm.TargetDisplay);
        Assert.Equal("None", vm.AuthScheme);
        Assert.Empty(vm.BearerToken);
        await vm.SendSingleAsync();

        Assert.Equal("https://test.invalid/api/orders?internal=secret", handler.Target!.AbsoluteUri);
        Assert.False(handler.HasCredentials);
        Assert.DoesNotContain("secret", Assert.Single(vm.RecentRequests).Label);
        Assert.Equal("Test", vm.RecentRequests[0].Environment);
    }

    [Fact]
    public async Task Curl_export_import_roundtrip_preserves_literal_json_and_url()
    {
        const string body = "@polski 'tekst'";
        using var request = MessageBuilder.BuildRequest("https://example.invalid/?one=1&two=2",
            "PATCH", "None", body, authScheme: "Bearer", bearerToken: "synthetic");
        var parsed = CurlImport.Parse(await RequestExporter.CurlAsync(request));
        Assert.Equal("PATCH", parsed.Method);
        Assert.Equal(request.RequestUri!.AbsoluteUri, parsed.Url);
        Assert.Equal("None", parsed.ContentType);
        Assert.Equal("synthetic", parsed.Bearer);
        Assert.Equal(body, parsed.Body);
    }

    [Theory]
    [InlineData("curl -d @request.json https://test.invalid")]
    [InlineData("curl --config example.txt https://test.invalid")]
    [InlineData("curl https://test.invalid && echo other")]
    [InlineData("curl -H \"Authorization: Bearer $TOKEN\" https://test.invalid")]
    [InlineData("curl 'https://test.invalid/{a,b}'")]
    [InlineData("curl https://one.invalid https://two.invalid")]
    [InlineData("curl -k https://test.invalid")]
    public void Curl_import_rejects_shells_files_and_unrepresented_options(string command) =>
        Assert.Throws<FormatException>(() => CurlImport.Parse(command));

    [Fact]
    public void Curl_import_prefills_without_sending_or_reusing_auth()
    {
        using var handler = new DemoHandler();
        using var client = new HttpClient(handler);
        var vm = Create(client);
        vm.BearerToken = "previous-token";
        vm.AuthScheme = "Bearer";
        Assert.True(vm.ImportCurl("curl -H 'Content-Type: application/json' --data-raw '{\"n\":1}' 'https://other.invalid/api'"));
        Assert.Equal("POST", vm.HttpMethod);
        Assert.Equal("{\"n\":1}", vm.RequestBody);
        Assert.Equal("application/json", vm.ContentType);
        Assert.Equal("None", vm.AuthScheme);
        Assert.Equal(0, handler.Count);
        Assert.False(vm.ImportCurl("curl -k https://bad.invalid"));
        Assert.Equal("https://other.invalid/api", vm.Url);
    }

    [AvaloniaFact]
    public async Task Send_button_shows_complete_response_without_opening_batch_table()
    {
        using var handler = new DemoHandler();
        using var client = new HttpClient(handler);
        var vm = Create(client);
        vm.Url = "https://sample.invalid/orders";
        vm.MessageCount = 8; // only the explicit Run action uses this setting
        var window = new MainWindow { DataContext = vm };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var button = window.FindControl<Button>("SendButton")!;
            var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
            Assert.True(button.IsEffectivelyEnabled && button.IsEffectivelyVisible && button.Bounds.Width > 0,
                $"Enabled={button.IsEffectivelyEnabled}, visible={button.IsEffectivelyVisible}, bounds={button.Bounds}, window={window.Bounds}");
            Assert.NotNull(button.Command);
            Assert.True(button.Command.CanExecute(null));
            var hit = window.GetVisualAt(point);
            Assert.True(hit == button || hit?.FindAncestorOfType<Button>() == button,
                $"Point {point} (button: {button.Bounds}; window: {window.Bounds}) hits {hit}");
            window.MouseMove(point);
            window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
            for (var i = 0; i < 50 && !vm.HasResponse; i++) await Task.Delay(20);

            Assert.True(handler.Count == 1, $"Calls={handler.Count}, url={vm.Url}, status={vm.ValidationStatus}");
            Assert.False(window.FindControl<DataGrid>("BatchResults")!.IsVisible);
            var view = window.FindControl<TextBox>("ResponseBodyView")!;
            Assert.True(view.IsEffectivelyVisible);
            Assert.Contains("9007199254740993.0", view.Text);
            Assert.Equal(DemoHandler.Raw, vm.ResponseRaw);
            Assert.Contains("X-Example: test", vm.ResponseHeaders, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("200", vm.ResponseSummary);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Pasting_curl_into_url_opens_the_request_for_review_without_sending()
    {
        using var handler = new DemoHandler();
        using var client = new HttpClient(handler);
        var vm = Create(client);
        var window = new MainWindow { DataContext = vm };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var url = window.FindControl<TextBox>("UrlBox")!;
            url.Focus();
            await window.Clipboard!.SetTextAsync("curl -X PATCH 'https://clipboard.invalid/orders'");
            url.RaiseEvent(new RoutedEventArgs(TextBox.PastingFromClipboardEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("https://clipboard.invalid/orders", vm.Url);
            Assert.Equal("PATCH", vm.HttpMethod);
            Assert.Equal(0, handler.Count);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Explicit_run_tracks_each_response_and_selects_inline_details()
    {
        using var handler = new DemoHandler();
        using var client = new HttpClient(handler);
        var vm = Create(client);
        vm.Url = "https://batch.invalid/orders";
        vm.MessageCount = 3;
        var window = new MainWindow { DataContext = vm };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            await vm.SendRequestsInParallel();
            Dispatcher.UIThread.RunJobs();
            var table = window.FindControl<DataGrid>("BatchResults")!;
            Assert.True(table.IsEffectivelyVisible);
            Assert.Equal(3, handler.Count);
            Assert.Equal(3, vm.HttpRequestResults.Count);
            table.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(2, vm.SelectedResult?.RequestNumber);
            Assert.Contains("#2", vm.ResponseSummary);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Response_does_not_follow_the_editor_between_dev_test_and_opened_requests()
    {
        using var handler = new DemoHandler();
        using var client = new HttpClient(handler);
        var persistence = new TestPersistence();
        var vm = new MainWindowViewModel(persistence, new FormatterService(), null!, client);
        vm.ApplyWorkspace(new("https://dev.invalid", "https://test.invalid", []));
        vm.SelectedEnvironment = "Dev";
        vm.Url = "/orders/a";
        var window = new MainWindow { DataContext = vm };
        window.Show();
        try
        {
            await vm.SendSingleAsync();
            Assert.Contains("GET /orders/a · Dev → https://dev.invalid", vm.ResponseSource);

            vm.SelectedEnvironment = "Test";
            Assert.False(vm.HasResponse);
            Assert.Empty(vm.ResponseSource);
            Assert.Equal(1, handler.Count);

            await vm.SendSingleAsync();
            Assert.Contains("GET /orders/a · Test → https://test.invalid", vm.ResponseSource);
            persistence.Data = new() { HttpMethod = "GET", Url = "/orders/a", RequestBody = "different saved request" };
            await vm.LoadAsync();
            Assert.False(vm.HasResponse);
            Assert.Equal(2, handler.Count);

            vm.Url = "/orders/b?key=synthetic-secret";
            await vm.SendSingleAsync();
            Assert.Contains("GET /orders/b · Test", vm.ResponseSource);
            Assert.DoesNotContain("synthetic-secret", vm.ResponseSource);
            Assert.Equal("/orders/b", handler.Target!.AbsolutePath);
            vm.MessageCount = 0;
            await vm.SendRequestsInParallel();
            Assert.False(vm.HasResponse);
            Assert.NotEmpty(vm.ValidationStatus);
            Assert.Equal(3, handler.Count);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Late_dev_response_never_reappears_after_switch_to_test()
    {
        using var handler = new DemoHandler { WaitForResponse = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        using var client = new HttpClient(handler);
        var vm = Create(client);
        vm.ApplyWorkspace(new("https://dev.invalid", "https://test.invalid", []));
        vm.SelectedEnvironment = "Dev";
        vm.Url = "/orders";
        var pending = vm.SendSingleAsync();
        Assert.Equal(1, handler.Count);
        vm.SelectedEnvironment = "Test";
        handler.WaitForResponse.SetResult();
        await pending;
        Assert.False(vm.HasResponse);
        Assert.Empty(vm.HttpRequestResults);
        Assert.Empty(vm.ResponseSource);
        Assert.Equal("https://dev.invalid/orders", handler.Target!.AbsoluteUri);
        await vm.SendSingleAsync();
        Assert.True(vm.HasResponse);
        Assert.Equal("https://test.invalid/orders", handler.Target!.AbsoluteUri);
    }

    [AvaloniaFact]
    public void Narrow_window_hides_collection_until_opened_without_squeezing_editors()
    {
        using var client = new HttpClient(new DemoHandler());
        var vm = Create(client);
        vm.CollectionPaneVisible = true;
        var window = new MainWindow { Width = 720, Height = 500, DataContext = vm };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var collection = window.FindControl<Grid>("CollectionPane")!;
            var request = window.FindControl<Grid>("RequestPane")!;
            var response = window.FindControl<Grid>("ResponsePane")!;
            Assert.True(vm.IsCompact);
            Assert.False(collection.IsEffectivelyVisible);
            Assert.True(response.Bounds.Width > request.Bounds.Width);
            var button = window.FindControl<Button>("CollectionsButton")!;
            var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
            window.MouseMove(point);
            window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.True(collection.IsEffectivelyVisible);
            Assert.False(request.IsEffectivelyVisible);
            Assert.False(response.IsEffectivelyVisible);
            Assert.True(collection.Bounds.Width > 650);
            Assert.Equal("Back to request", button.Content);
        }
        finally { window.Close(); }
    }

    [Fact]
    public void Body_content_type_picker_maps_preset_and_custom_values_without_losing_media_type()
    {
        using var client = new HttpClient(new DemoHandler());
        var vm = Create(client);
        vm.BodyContentType = "None";
        Assert.Equal("None", vm.ContentType);
        vm.BodyContentType = "Other…";
        Assert.True(vm.OtherEnabled);
        vm.CustomContentType = "application/problem+json; charset=utf-8";
        Assert.Equal("application/problem+json; charset=utf-8", vm.ContentType);
        Assert.Equal("Other…", vm.BodyContentType);
        vm.BodyContentType = "application/xml";
        Assert.False(vm.OtherEnabled);
        Assert.Equal("application/xml", vm.ContentType);
    }

    private static MainWindowViewModel Create(HttpClient client) =>
        new(new TestPersistence(), new FormatterService(), null!, client);

    private sealed class TestPersistence : IPersistenceService
    {
        public HttpRequestPersistentDataModel? Data { get; set; }
        public Task<HttpRequestPersistentDataModel?> LoadAsync() => Task.FromResult(Data);
        public Task SaveAsync(HttpRequestPersistentDataModel model) => Task.CompletedTask;
    }

    private sealed class DemoHandler : HttpMessageHandler
    {
        internal const string Raw = "{\"id\":9007199254740993.0,\"result\":\"a complete example instead of a short table preview\"}";
        internal int Count;
        internal Uri? Target;
        internal bool HasCredentials;
        internal TaskCompletionSource? WaitForResponse;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Count++;
            Target = request.RequestUri;
            HasCredentials = request.Headers.Contains("Authorization") || request.Headers.Contains("Ocp-Apim-Subscription-Key");
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(Raw, Encoding.UTF8, "application/json")
            };
            response.Headers.Add("X-Example", "test");
            if (WaitForResponse != null) await WaitForResponse.Task.WaitAsync(cancellationToken);
            return response;
        }
    }
}
