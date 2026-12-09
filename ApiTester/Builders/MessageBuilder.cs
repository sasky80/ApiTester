namespace ApiTester.Builders
{
    using System;
    using System.Collections.Generic;
    using System.Net.Http;
    using System.Net.Http.Headers;
    using ApiTester.Models;

    public static class MessageBuilder
    {
        public static HttpRequestMessage BuildRequest(string url, string method, string contentType, string body, IEnumerable<HeaderEntry>? headers = null, string? authScheme = null, string? basicUser = null, string? basicPass = null, string? bearerToken = null, string? apiKey = null, string? apiKeyLocation = null, string? apiKeyName = null)
        {
            var request = new HttpRequestMessage(new HttpMethod(method), url);
            try
            {
                PopulateContentAndHeaders(request, contentType, body, headers);
                ApplyAuthentication(request, authScheme, basicUser, basicPass, bearerToken, apiKey, apiKeyLocation, apiKeyName);
                return request;
            }
            catch
            {
                request.Dispose();
                throw;
            }
        }

        private static void PopulateContentAndHeaders(HttpRequestMessage request, string contentType, string body, IEnumerable<HeaderEntry>? headers)
        {
            var method = request.Method;
            var hasContentType = !string.IsNullOrWhiteSpace(contentType)
                && !string.Equals(contentType.Trim(), "None", StringComparison.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(body) || (hasContentType &&
                (method == HttpMethod.Post || method == HttpMethod.Put || method == HttpMethod.Patch)))
            {
                var mediaType = hasContentType ? MediaTypeHeaderValue.Parse(contentType) : null;
                var charset = mediaType?.CharSet?.Trim('"');
                var encoding = string.IsNullOrWhiteSpace(charset) ? new System.Text.UTF8Encoding(false, true) :
                    System.Text.Encoding.GetEncoding(charset, System.Text.EncoderFallback.ExceptionFallback, System.Text.DecoderFallback.ExceptionFallback);
                request.Content = new ByteArrayContent(encoding.GetBytes(body ?? string.Empty));
                request.Content.Headers.ContentType = mediaType;
            }

            if (headers == null)
                return;

            foreach (var header in headers)
            {
                var name = header?.Name?.Trim();
                if (string.IsNullOrEmpty(name) || name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
                    continue;

                var value = header!.Value ?? string.Empty;
                if (request.Headers.TryAddWithoutValidation(name, value))
                    continue;

                if (request.Content == null)
                {
                    request.Content = new ByteArrayContent(Array.Empty<byte>());
                    if (hasContentType)
                        request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
                }

                if (!request.Content.Headers.TryAddWithoutValidation(name, value))
                    throw new FormatException($"Header '{name}' is not valid for an HTTP request.");
            }
        }

        private static void ApplyAuthentication(HttpRequestMessage request, string? authScheme, string? basicUser,
            string? basicPass, string? bearerToken, string? apiKey, string? apiKeyLocation, string? apiKeyName)
        {
            // Apply authentication (if not already present in headers)
            if (!string.IsNullOrWhiteSpace(authScheme))
            {
                var scheme = authScheme?.Trim();
                if (string.Equals(scheme, "Basic", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(basicUser))
                {
                    var creds = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"{basicUser}:{basicPass}"));
                    if (!request.Headers.Contains("Authorization"))
                    {
                        request.Headers.TryAddWithoutValidation("Authorization", $"Basic {creds}");
                    }
                }
                else if (string.Equals(scheme, "Bearer", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(bearerToken))
                {
                    if (!request.Headers.Contains("Authorization"))
                    {
                        request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {bearerToken}");
                    }
                }
                else if (string.Equals(scheme, "ApiKey", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(apiKey))
                {
                    if (!string.Equals(apiKeyLocation, "Query", StringComparison.OrdinalIgnoreCase))
                    {
                        var headerName = string.IsNullOrWhiteSpace(apiKeyName) ? "X-API-KEY" : apiKeyName;
                        request.Headers.Remove(headerName);
                        if (!request.Headers.TryAddWithoutValidation(headerName, apiKey))
                            throw new FormatException("Invalid API key header name.");
                    }
                    else // Query
                    {
                        var uriBuilder = new UriBuilder(request.RequestUri!);
                        var q = System.Web.HttpUtility.ParseQueryString(uriBuilder.Query);
                        var paramName = string.IsNullOrWhiteSpace(apiKeyName) ? "api_key" : apiKeyName;
                        q[paramName] = apiKey;
                        uriBuilder.Query = q.ToString();
                        request.RequestUri = uriBuilder.Uri;
                    }
                }
            }
        }
    }
}
