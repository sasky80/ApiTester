using System;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;

namespace ApiTester.Builders;

public static class RequestExporter
{
    // This export targets POSIX shells (bash/zsh). A URL is one literal argument.
    public static async Task<string> CurlAsync(HttpRequestMessage request)
    {
        var command = new StringBuilder("curl --disable --globoff --request ").Append(QuotePosix(request.Method.Method));
        AddCurlHeaders(command, request.Headers);
        if (request.Content != null)
        {
            AddCurlHeaders(command, request.Content.Headers);
            if (request.Content.Headers.ContentType == null)
                command.Append(" --header 'Content-Type:'");

            var bytes = await request.Content.ReadAsByteArrayAsync();
            var utf8 = Encoding.UTF8.GetString(bytes);
            if (!utf8.Contains('\0') && Encoding.UTF8.GetBytes(utf8).AsSpan().SequenceEqual(bytes))
            {
                // Unlike --data-binary, --data-raw treats a leading @ as literal text.
                command.Append(" --data-raw ").Append(QuotePosix(utf8));
            }
            else
            {
                var escaped = new StringBuilder();
                foreach (var b in bytes)
                    escaped.Append("\\0").Append(Convert.ToString(b, 8).PadLeft(3, '0'));
                command.Insert(0, "printf '%b' " + QuotePosix(escaped.ToString()) + " | ");
                command.Append(" --data-binary @-");
            }
        }

        return command.Append(" -- ").Append(QuotePosix(request.RequestUri!.AbsoluteUri)).ToString();
    }

    public static async Task<string> PowerShellAsync(HttpRequestMessage request)
    {
        var script = new StringBuilder();
        script.AppendLine("Add-Type -AssemblyName System.Net.Http");
        script.AppendLine("$handler = [System.Net.Http.HttpClientHandler]::new()");
        script.AppendLine("$handler.UseCookies = $false");
        script.AppendLine("$handler.AllowAutoRedirect = $false");
        script.AppendLine("$client = [System.Net.Http.HttpClient]::new($handler)");
        script.AppendLine($"$request = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::new({QuotePowerShell(request.Method.Method)}), {QuotePowerShell(request.RequestUri!.AbsoluteUri)})");
        script.AppendLine("try {");
        AddPowerShellHeaders(script, "$request.Headers", request.Headers);
        if (request.Content != null)
        {
            var body = Convert.ToBase64String(await request.Content.ReadAsByteArrayAsync());
            script.AppendLine($"    $request.Content = [System.Net.Http.ByteArrayContent]::new([Convert]::FromBase64String('{body}'))");
            AddPowerShellHeaders(script, "$request.Content.Headers", request.Content.Headers);
        }

        script.AppendLine("    $response = $client.SendAsync($request).GetAwaiter().GetResult()");
        script.AppendLine("    try {");
        script.AppendLine("        $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()");
        script.AppendLine("    } finally { $response.Dispose() }");
        script.AppendLine("} finally { $request.Dispose(); $client.Dispose() }");
        return script.ToString();
    }

    private static void AddCurlHeaders(StringBuilder command, System.Net.Http.Headers.HttpHeaders headers)
    {
        foreach (var header in headers)
            foreach (var value in header.Value)
                command.Append(" --header ").Append(QuotePosix(value.Length == 0 ? header.Key + ";" : header.Key + ": " + value));
    }

    private static void AddPowerShellHeaders(StringBuilder script, string target, System.Net.Http.Headers.HttpHeaders headers)
    {
        foreach (var header in headers)
            foreach (var value in header.Value)
                script.AppendLine($"    [void]{target}.TryAddWithoutValidation({QuotePowerShell(header.Key)}, {QuotePowerShell(value)})");
    }

    private static string QuotePosix(string value) => "'" + value.Replace("'", "'\"'\"'") + "'";
    private static string QuotePowerShell(string value) => "'" + value.Replace("'", "''")
        .Replace("\u2018", "\u2018\u2018").Replace("\u2019", "\u2019\u2019")
        .Replace("\u201a", "\u201a\u201a").Replace("\u201b", "\u201b\u201b") + "'";
}
