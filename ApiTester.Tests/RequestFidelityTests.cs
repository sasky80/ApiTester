using ApiTester.Builders;
using ApiTester.Models;
using ApiTester.Services;
using ApiTester.ViewModels;
using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ApiTester.Tests;

public class RequestFidelityTests
{
    [Theory]
    [InlineData("None", null)]
    [InlineData("application/json; charset=utf-8", "application/json; charset=utf-8")]
    public async Task Builder_preserves_body_and_content_headers(string contentType, string? expected)
    {
        using var request = MessageBuilder.BuildRequest("https://example.invalid", "DELETE", contentType,
            "body", new[] { new HeaderEntry { Name = "Content-Language", Value = "pl" } });

        Assert.Equal("body", await request.Content!.ReadAsStringAsync());
        Assert.Equal(expected, request.Content.Headers.ContentType?.ToString());
        Assert.Equal("pl", Assert.Single(request.Content.Headers.ContentLanguage));
    }

    [Fact]
    public async Task Send_preserves_exact_json_and_ignores_saved_concurrency_when_disabled()
    {
        using var handler = new RecordingHandler();
        using var client = new HttpClient(handler);
        const string body = "{ \"n\": 9007199254740993.0, \"date\": \"2026-12-09T12:00:00.000Z\" }";
        var vm = MakeViewModel(client);
        vm.RequestBody = body;
        vm.MessageCount = 3;
        vm.NumberOfThreads = 3;
        vm.SendInParallel = false;

        await vm.SendRequestsInParallel();

        Assert.Equal(3, handler.Requests.Count);
        Assert.All(handler.Requests, request => Assert.Equal(body, request.Body));
        Assert.Equal(body, vm.RequestBody);
        Assert.Equal(1, handler.Peak);
        Assert.All(vm.HttpRequestResults, result => Assert.Equal(200, result.ResponseCode));
    }

    [Fact]
    public async Task Send_allows_concurrency_when_enabled()
    {
        using var handler = new RecordingHandler(waitForSecond: true);
        using var client = new HttpClient(handler);
        var vm = MakeViewModel(client);
        vm.MessageCount = 2;
        vm.NumberOfThreads = 2;
        vm.SendInParallel = true;

        await vm.SendRequestsInParallel();

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(2, handler.Peak);
        Assert.All(vm.HttpRequestResults, result => Assert.Equal(200, result.ResponseCode));
    }

    [Fact]
    public async Task Load_then_send_does_not_reuse_previous_credentials()
    {
        using var handler = new RecordingHandler();
        using var client = new HttpClient(handler);
        var store = new TestPersistence
        {
            Data = new() { Url = "https://second.invalid", HttpMethod = "GET", ContentType = "None" }
        };
        var vm = MakeViewModel(client, store);
        vm.AuthScheme = "Bearer";
        vm.BearerToken = "synthetic-token";
        vm.BasicUsername = "old-user";
        vm.BasicPassword = "old-password";
        vm.ApiKey = "old-key";
        vm.Headers.Add(new HeaderEntry { Name = "Cookie", Value = "old-cookie" });

        await vm.LoadAsync();
        await vm.SendRequestsInParallel();

        var request = Assert.Single(handler.Requests);
        Assert.Equal("second.invalid", request.Uri.Host);
        Assert.Null(request.Authorization);
        Assert.False(request.HasCookie);
        Assert.Equal("None", vm.AuthScheme);
        Assert.All(new[] { vm.BearerToken, vm.BasicUsername, vm.BasicPassword, vm.ApiKey }, value => Assert.Empty(value));
    }

    [Fact]
    public async Task Save_omits_manual_credentials_and_round_trips_none()
    {
        using var client = new HttpClient();
        var store = new TestPersistence();
        var vm = MakeViewModel(client, store);
        vm.ContentType = "None";
        vm.ApiKeyName = "X-Custom-Key";
        vm.Headers.Add(new HeaderEntry { Name = " authorization ", Value = "discard" });
        vm.Headers.Add(new HeaderEntry { Name = "Cookie", Value = "discard" });
        vm.Headers.Add(new HeaderEntry { Name = "x-custom-key", Value = "discard" });
        vm.Headers.Add(new HeaderEntry { Name = "X-Trace", Value = "retain" });

        await vm.SaveAsync();

        var header = Assert.Single(store.Data!.Headers);
        Assert.Equal("X-Trace", header.Name);
        Assert.Equal("retain", header.Value);
        vm.ContentType = "application/json";
        await vm.LoadAsync();
        Assert.Equal("None", vm.ContentType);
        Assert.Equal("X-Trace", Assert.Single(vm.Headers).Name);
    }

    [Fact]
    public async Task Exports_include_resolved_auth_and_keep_url_as_one_argument()
    {
        const string body = "@polski tekst";
        using var request = MessageBuilder.BuildRequest("https://example.invalid/?one=1&two=2", "POST", "None", body,
            authScheme: "Bearer", bearerToken: "synthetic-token");

        var curl = await RequestExporter.CurlAsync(request);
        var ps = await RequestExporter.PowerShellAsync(request);

        Assert.Contains("'Authorization: Bearer synthetic-token'", curl);
        Assert.Contains("--header 'Content-Type:'", curl);
        Assert.Contains("--data-raw '@polski tekst' -- 'https://example.invalid/?one=1&two=2'", curl);
        Assert.Contains("('Authorization', 'Bearer synthetic-token')", ps);
        Assert.Contains(Convert.ToBase64String(Encoding.UTF8.GetBytes(body)), ps);
        Assert.DoesNotContain("('Content-Type'", ps);
    }

    [Fact]
    public async Task Exports_preserve_bytes_in_a_declared_non_utf8_charset()
    {
        using var request = MessageBuilder.BuildRequest("https://example.invalid", "POST",
            "text/plain; charset=iso-8859-1", "café");
        Assert.Equal(new byte[] { 99, 97, 102, 233 }, await request.Content!.ReadAsByteArrayAsync());

        var curl = await RequestExporter.CurlAsync(request);
        var ps = await RequestExporter.PowerShellAsync(request);
        Assert.StartsWith("printf '%b' '", curl);
        Assert.Contains(@"\0351", curl);
        Assert.Contains("--data-binary @-", curl);
        Assert.Contains("Y2Fm6Q==", ps);
    }

    private static MainWindowViewModel MakeViewModel(HttpClient client, TestPersistence? store = null) =>
        new(store ?? new TestPersistence(), new FormatterService(), null!, client)
        { Url = "https://first.invalid", HttpMethod = "POST" };

    private sealed class TestPersistence : IPersistenceService
    {
        public HttpRequestPersistentDataModel? Data { get; set; }
        public Task<HttpRequestPersistentDataModel?> LoadAsync() => Task.FromResult(Data);
        public Task SaveAsync(HttpRequestPersistentDataModel data)
        {
            Data = data;
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingHandler(bool waitForSecond = false) : HttpMessageHandler
    {
        private readonly TaskCompletionSource _second = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _active;
        public int Peak { get; private set; }
        public System.Collections.Concurrent.ConcurrentQueue<(Uri Uri, string? Authorization, bool HasCookie, string? Body)> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var active = Interlocked.Increment(ref _active);
            lock (Requests)
                Peak = Math.Max(Peak, active);
            if (active == 2)
                _second.TrySetResult();

            try
            {
                if (waitForSecond)
                    await _second.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
                else
                    await Task.Delay(20, cancellationToken);

                Requests.Enqueue((request.RequestUri!, request.Headers.Authorization?.ToString(),
                    request.Headers.Contains("Cookie"), request.Content == null ? null : await request.Content.ReadAsStringAsync(cancellationToken)));
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("ok") };
            }
            finally
            {
                Interlocked.Decrement(ref _active);
            }
        }
    }
}
