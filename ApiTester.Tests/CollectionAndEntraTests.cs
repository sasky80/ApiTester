using ApiTester.Models;
using ApiTester.Services;
using ApiTester.ViewModels;
using ApiTester.Views;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Newtonsoft.Json;
using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ApiTester.Tests;

public class CollectionAndEntraTests
{
    [Fact]
    public async Task Collection_groups_files_and_filters_without_loading_responses()
    {
        using var root = new TestFolder();
        var store = new RequestCollection(root.Path);
        var data = new HttpRequestPersistentDataModel { Url = "/orders", HttpMethod = "GET", UseEntraOAuth = true };
        await store.SaveAsync("Orders/List.request.json", data, null);
        await store.SaveAsync("Orders/Create.request.json", data, null);
        await store.SaveAsync("Health.request.json", data, null);
        await File.WriteAllTextAsync(System.IO.Path.Combine(root.Path, "unrelated.json"), "{}");

        var result = Assert.Single(store.Scan("orders/list"));
        Assert.Equal("Orders", result.Name);
        Assert.Equal("Orders/List.request.json", Assert.Single(result.Children).RelativePath);
        var read = await store.ReadAsync("Orders/List.request.json");
        Assert.Equal("/orders", read.Data.Url);
        Assert.True(read.Data.UseEntraOAuth);
        Assert.Equal(2, store.Scan("").Count);
    }

    [Theory]
    [InlineData("../Outside.request.json")]
    [InlineData("/Outside.request.json")]
    [InlineData(".git/Outside.request.json")]
    [InlineData("C:/Outside.request.json")]
    [InlineData("sub\\Outside.request.json")]
    public async Task Collection_rejects_nonportable_and_out_of_root_paths(string name)
    {
        using var root = new TestFolder();
        var store = new RequestCollection(root.Path);
        await Assert.ThrowsAsync<FormatException>(() => store.SaveAsync(name, new(), null));
        Assert.Empty(Directory.GetFileSystemEntries(root.Path));
    }

    [Fact]
    public async Task Collection_does_not_replace_unopened_or_externally_changed_files()
    {
        using var root = new TestFolder();
        var store = new RequestCollection(root.Path);
        var request = new HttpRequestPersistentDataModel { Url = "/initial", HttpMethod = "GET" };
        const string relative = "Check.request.json";
        await store.SaveAsync(relative, request, null);
        var original = await store.ReadAsync(relative);

        await Assert.ThrowsAsync<IOException>(() => store.SaveAsync(relative, new(), null));
        request.Url = "/external";
        await store.SaveAsync(relative, request, original.Hash);
        request.Url = "/stale";
        await Assert.ThrowsAsync<IOException>(() => store.SaveAsync(relative, request, original.Hash));
        Assert.Equal("/external", (await store.ReadAsync(relative)).Data.Url);
        Assert.Single(Directory.GetFiles(root.Path));
    }

    [AvaloniaFact]
    public async Task Collection_window_binds_tree_and_loads_request_for_editing_only()
    {
        using var root = new TestFolder();
        using var handler = new DemoHandler();
        using var client = new HttpClient(handler);
        var vm = Create(client);
        vm.Url = "https://sample.invalid/orders";
        await vm.OpenCollectionFolderAsync(root.Path);
        vm.NewCollectionRequest = "Orders/List";
        Assert.True(await vm.SaveCollectionRequestAsync(update: false));
        vm.Url = "https://sample.invalid/other";
        var window = new MainWindow { DataContext = vm };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var tree = window.FindControl<TreeView>("CollectionTree")!;
            Assert.True(tree.IsEffectivelyVisible);
            tree.SelectedItem = Assert.Single(Assert.Single(vm.CollectionNodes).Children);
            await vm.LoadCollectionRequestAsync();
            Assert.Equal("https://sample.invalid/orders", vm.Url);
            Assert.Equal("Orders/List.request.json", vm.LoadedCollectionFile);
            Assert.Equal(0, handler.Count);
        }
        finally { window.Close(); }
    }

    [Fact]
    public async Task OAuth_sign_in_does_not_send_and_token_is_only_used_for_approved_origin()
    {
        using var handler = new DemoHandler();
        using var client = new HttpClient(handler);
        using var root = new TestFolder();
        var vm = CreateEntra(client);
        RequestWorkspace.Settings? persisted = null;
        vm.WriteWorkspaceSettings = value => persisted = value;
        await vm.SignInToEntraAsync();
        Assert.Equal(0, handler.Count);
        Assert.DoesNotContain("synthetic-token", JsonConvert.SerializeObject(persisted));
        await vm.SendSingleAsync();
        Assert.Equal("Bearer synthetic-token", handler.LastAuth);
        Assert.Equal(1, handler.Count);

        await vm.OpenCollectionFolderAsync(root.Path);
        vm.NewCollectionRequest = "Orders/List";
        Assert.True(await vm.SaveCollectionRequestAsync(update: false));
        var contents = await File.ReadAllTextAsync(System.IO.Path.Combine(root.Path, "Orders", "List.request.json"));
        Assert.Contains("\"UseEntraOAuth\": true", contents);
        Assert.DoesNotContain("synthetic-token", contents);
        Assert.DoesNotContain(vm.EntraClientId, contents);

        vm.Url = "https://other.invalid/orders";
        await vm.SendSingleAsync();
        Assert.Equal(1, handler.Count);
        Assert.Contains("Sign in under Auth", vm.ValidationStatus);
    }

    [Fact]
    public async Task OAuth_refuses_http_and_host_override_before_interactive_sign_in()
    {
        using var handler = new DemoHandler();
        using var client = new HttpClient(handler);
        var vm = CreateEntra(client);
        var browserCalls = 0;
        vm.AcquireEntraSession = (_, _) =>
        {
            browserCalls++;
            return Task.FromResult<IEntraSession>(new FakeSession());
        };
        vm.Url = "http://sample.invalid/orders";
        await vm.SignInToEntraAsync();
        Assert.Contains("HTTPS", vm.EntraStatus);
        vm.Url = "https://sample.invalid/orders";
        vm.Headers.Add(new HeaderEntry { Name = "Host", Value = "other.invalid" });
        await vm.SignInToEntraAsync();
        Assert.Contains("Host", vm.EntraStatus);
        Assert.Equal(0, browserCalls);
        Assert.Equal(0, handler.Count);
    }

    [Fact]
    public async Task OAuth_discards_pending_token_when_origin_changes()
    {
        using var handler = new DemoHandler();
        using var client = new HttpClient(handler);
        var vm = CreateEntra(client);
        var session = new FakeSession(new(TaskCreationOptions.RunContinuationsAsynchronously));
        vm.AcquireEntraSession = (_, _) => Task.FromResult<IEntraSession>(session);
        await vm.SignInToEntraAsync();
        var pending = vm.SendSingleAsync();
        vm.Url = "https://other.invalid";
        session.Gate!.SetResult("synthetic-token");
        await pending;
        Assert.Equal(0, handler.Count);
        Assert.Contains("changed", vm.ValidationStatus);
    }

    private static MainWindowViewModel Create(HttpClient client) => new(new TestPersistence(), new FormatterService(), null!, client)
    {
        WriteWorkspaceSettings = _ => { }
    };

    private static MainWindowViewModel CreateEntra(HttpClient client)
    {
        var vm = Create(client);
        vm.Url = "https://sample.invalid/orders";
        vm.AuthScheme = MainWindowViewModel.EntraScheme;
        vm.EntraTenantId = Guid.NewGuid().ToString();
        vm.EntraClientId = Guid.NewGuid().ToString();
        vm.EntraScopes = "api://sample/access_as_user";
        vm.AcquireEntraSession = (_, _) => Task.FromResult<IEntraSession>(new FakeSession());
        return vm;
    }

    private sealed class FakeSession(TaskCompletionSource<string>? gate = null) : IEntraSession
    {
        internal TaskCompletionSource<string>? Gate => gate;
        public Task<string> GetTokenAsync(CancellationToken cancellation) => gate?.Task ?? Task.FromResult("synthetic-token");
    }

    private sealed class DemoHandler : HttpMessageHandler
    {
        internal int Count;
        internal string? LastAuth;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Count++;
            LastAuth = request.Headers.Authorization?.ToString();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") });
        }
    }

    private sealed class TestPersistence : IPersistenceService
    {
        public Task<HttpRequestPersistentDataModel?> LoadAsync() => Task.FromResult<HttpRequestPersistentDataModel?>(null);
        public Task SaveAsync(HttpRequestPersistentDataModel model) => Task.CompletedTask;
    }

    private sealed class TestFolder : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("apitester-collection-").FullName;
        public void Dispose() => Directory.Delete(Path, true);
    }
}
