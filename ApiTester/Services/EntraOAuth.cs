using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Identity.Client;

namespace ApiTester.Services;

internal sealed record EntraOptions(Guid TenantId, Guid ClientId, string[] Scopes)
{
    internal static EntraOptions Parse(string tenant, string client, string scopes)
    {
        if (!Guid.TryParse(tenant, out var tenantId) || tenantId == Guid.Empty ||
            !Guid.TryParse(client, out var clientId) || clientId == Guid.Empty)
            throw new FormatException("Enter the Entra directory (tenant) ID and application (client) ID.");
        var values = (scopes ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.Ordinal).ToArray();
        if (values.Length is 0 or > 20 || values.Any(value => value.Length > 512))
            throw new FormatException("Enter one or more delegated API scopes, separated by spaces.");
        return new EntraOptions(tenantId, clientId, values);
    }
}

internal interface IEntraSession
{
    Task<string> GetTokenAsync(CancellationToken cancellation);
}

internal static class EntraOAuth
{
    internal static async Task<IEntraSession> SignInAsync(EntraOptions options, CancellationToken cancellation)
    {
        // MSAL manages OAuth authorization code + PKCE, state and the loopback callback.
        // No cache serialization is registered: access and refresh tokens remain in memory.
        var app = PublicClientApplicationBuilder.Create(options.ClientId.ToString())
            .WithAuthority(AzureCloudInstance.AzurePublic, options.TenantId.ToString())
            .WithRedirectUri("http://localhost")
            .Build();

        var result = await app.AcquireTokenInteractive(options.Scopes)
            .WithUseEmbeddedWebView(false)
            .WithPrompt(Prompt.SelectAccount)
            .ExecuteAsync(cancellation);
        return new Session(app, result.Account, options.Scopes);
    }

    private sealed class Session(IPublicClientApplication app, IAccount account, string[] scopes) : IEntraSession
    {
        public async Task<string> GetTokenAsync(CancellationToken cancellation) =>
            (await app.AcquireTokenSilent(scopes, account).ExecuteAsync(cancellation)).AccessToken;
    }
}
