using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;

namespace ApiTester.Services;

internal static class RequestWorkspace
{
    internal const string BaseUrlToken = "{{baseUrl}}";

    internal static Uri Resolve(string input, string baseUrl)
    {
        input = (input ?? "").Trim();
        if (input.StartsWith(BaseUrlToken, StringComparison.Ordinal))
        {
            var tail = input[BaseUrlToken.Length..];
            if (tail.Length == 0) return ParseBase(baseUrl);
            input = tail;
            if (!input.StartsWith('/'))
                throw new FormatException("Put a slash after {{baseUrl}}.");
        }

        if (input.StartsWith('/'))
        {
            if (input.StartsWith("//", StringComparison.Ordinal) || input.Contains('\\'))
                throw new FormatException("Use an environment-relative path such as /api/orders.");
            var root = ParseBase(baseUrl);
            var target = ParseHttp(root.AbsoluteUri.TrimEnd('/') + input);
            if (target.GetLeftPart(UriPartial.Authority) != root.GetLeftPart(UriPartial.Authority))
                throw new FormatException("The path must stay on the selected environment host.");
            return target;
        }

        return ParseHttp(input);
    }

    internal static Uri ParseHttp(string value)
    {
        if (value.Contains('\\') || value.Any(char.IsControl) ||
            !Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            (uri.Scheme != "https" && uri.Scheme != "http") ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Fragment))
            throw new FormatException("Use an HTTP(S) URL without embedded credentials or a fragment.");
        return uri;
    }

    internal static Uri ParseBase(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new FormatException("Set the base URL for this environment.");
        var uri = ParseHttp(value.Trim());
        if (!string.IsNullOrEmpty(uri.Query))
            throw new FormatException("The environment base URL cannot contain a query string.");
        return uri;
    }

    internal static string HistoryTarget(Uri uri) => uri.GetLeftPart(UriPartial.Authority);

    internal static string SettingsFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ApiTester", "workspace.json");

    internal sealed record Settings(string Dev, string Test, string[]? RecentFiles,
        EntraOptions? Entra = null, string? CollectionFolder = null);

    internal static Settings Read()
    {
        try
        {
            return JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsFile)) ?? new("", "", []);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new("", "", []);
        }
    }

    internal static void Save(Settings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
        var temporary = SettingsFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(settings));
            File.Move(temporary, SettingsFile, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
