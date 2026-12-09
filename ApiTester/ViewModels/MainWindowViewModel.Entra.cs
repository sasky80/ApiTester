using System;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reactive;
using System.Threading;
using System.Threading.Tasks;
using ApiTester.Services;
using Microsoft.Identity.Client;
using ReactiveUI;

namespace ApiTester.ViewModels;

public partial class MainWindowViewModel
{
    internal const string EntraScheme = "Entra";
    private string _entraTenant = "", _entraClient = "", _entraScopes = "", _entraStatus = "";
    private string? _entraOrigin;
    private IEntraSession? _entraSession;
    private CancellationTokenSource? _signInCancellation;
    private int _entraGeneration;
    private EntraOptions? _rememberedEntra;

    internal Func<EntraOptions, CancellationToken, Task<IEntraSession>> AcquireEntraSession { get; set; }
        = EntraOAuth.SignInAsync;

    public string EntraTenantId
    {
        get => _entraTenant;
        set { if (_entraTenant != value) ClearEntraSession(); this.RaiseAndSetIfChanged(ref _entraTenant, value); }
    }

    public string EntraClientId
    {
        get => _entraClient;
        set { if (_entraClient != value) ClearEntraSession(); this.RaiseAndSetIfChanged(ref _entraClient, value); }
    }

    public string EntraScopes
    {
        get => _entraScopes;
        set { if (_entraScopes != value) ClearEntraSession(); this.RaiseAndSetIfChanged(ref _entraScopes, value); }
    }

    public string EntraStatus
    {
        get => _entraStatus;
        private set => this.RaiseAndSetIfChanged(ref _entraStatus, value);
    }

    public ReactiveCommand<Unit, Unit> EntraSignInCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> EntraForgetCommand { get; private set; } = null!;

    private void InitializeEntraCommands()
    {
        EntraSignInCommand = ReactiveCommand.CreateFromTask(SignInToEntraAsync);
        EntraForgetCommand = ReactiveCommand.Create(() =>
        {
            ClearEntraSession();
            EntraStatus = "Local session cleared. This does not sign you out of your browser.";
        });
    }

    private void ClearEntraSession()
    {
        _entraGeneration++;
        _signInCancellation?.Cancel();
        _entraOrigin = null;
        _entraSession = null;
        EntraStatus = "";
    }

    private void ResetEntraForTarget(Uri? target)
    {
        if (_entraOrigin != null && (target == null ||
            !string.Equals(RequestWorkspace.HistoryTarget(target), _entraOrigin, StringComparison.OrdinalIgnoreCase)))
        {
            ClearEntraSession();
            EntraStatus = "Target changed. Sign in again for this origin.";
        }
    }

    internal async Task SignInToEntraAsync()
    {
        ClearEntraSession();
        var generation = _entraGeneration;
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        _signInCancellation = cancellation;
        try
        {
            var target = ResolveTarget();
            EnsureEntraTarget(target);
            var options = EntraOptions.Parse(EntraTenantId, EntraClientId, EntraScopes);
            _entraOrigin = RequestWorkspace.HistoryTarget(target);
            EntraStatus = $"Complete sign-in in your browser for {_entraOrigin}.";
            var session = await AcquireEntraSession(options, cancellation.Token);
            if (generation != _entraGeneration) return;
            _entraSession = session;
            _rememberedEntra = options;
            EntraStatus = $"Signed in for {_entraOrigin}.";
            try { SaveWorkspaceSettings(_devBase, _testBase); }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            { EntraStatus += " The sign-in settings could not be saved."; }
        }
        catch (OperationCanceledException)
        { if (generation == _entraGeneration) EntraStatus = "Sign-in canceled or timed out."; }
        catch (FormatException ex)
        { if (generation == _entraGeneration) EntraStatus = ex.Message; }
        catch (MsalException)
        { if (generation == _entraGeneration) EntraStatus = "Entra sign-in failed. Check the tenant, client ID, delegated scopes and http://localhost redirect URI."; }
        catch (Exception ex) when (ex is System.IO.IOException or InvalidOperationException or
            System.ComponentModel.Win32Exception or HttpRequestException or NotSupportedException)
        { if (generation == _entraGeneration) EntraStatus = "Could not complete browser sign-in. Check browser availability and network."; }
        finally { if (ReferenceEquals(_signInCancellation, cancellation)) _signInCancellation = null; }
    }

    private void EnsureEntraTarget(Uri target)
    {
        if (target.Scheme != Uri.UriSchemeHttps)
            throw new FormatException("Entra tokens are only sent to HTTPS API URLs.");
        if (Headers.Any(h => string.Equals(h.Name?.Trim(), "Host", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(h.Name?.Trim(), "Authorization", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(h.Name?.Trim(), "Proxy-Authorization", StringComparison.OrdinalIgnoreCase)))
            throw new FormatException("Remove custom Host and Authorization headers when using Entra OAuth.");
    }

    private async Task<Func<HttpRequestMessage>> WithEntraTokenAsync(Uri target, Func<HttpRequestMessage> buildRequest)
    {
        EnsureEntraTarget(target);
        var origin = RequestWorkspace.HistoryTarget(target);
        if (_entraSession is not { } session || !string.Equals(_entraOrigin, origin, StringComparison.OrdinalIgnoreCase))
            throw new FormatException("Sign in under Auth → Entra OAuth for this HTTPS origin before sending.");

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var generation = _entraGeneration;
        string token;
        try { token = await session.GetTokenAsync(cancellation.Token); }
        catch (Exception ex) when (ex is MsalException or OperationCanceledException or HttpRequestException)
        { throw new FormatException("Could not renew the Entra token. Check your connection or sign in again."); }
        if (string.IsNullOrWhiteSpace(token) || generation != _entraGeneration || AuthScheme != EntraScheme)
            throw new FormatException("Entra settings or destination changed. Review the request and retry.");

        return () =>
        {
            var request = buildRequest();
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return request;
        };
    }
}
