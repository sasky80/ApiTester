using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using ApiTester.Models;

namespace ApiTester.Services;

internal static class CurlImport
{
    internal sealed record Request(string Method, string Url, string ContentType, string Body,
        IReadOnlyList<SerializableHeader> Headers, string? User, string? Password, string? Bearer);

    internal static bool LooksLikeCommand(string value) =>
        Regex.IsMatch(value.TrimStart(), @"\Acurl(?:\.exe)?\s", RegexOptions.IgnoreCase);

    internal static Request Parse(string command)
    {
        if (string.IsNullOrWhiteSpace(command)) throw new FormatException("Paste a cURL command first.");
        if (command.Length > 1_000_000) throw new FormatException("The pasted command is too large.");
        var args = Tokenize(command);
        if (args.Count == 0 || !new[] { "curl", "curl.exe" }.Contains(args[0], StringComparer.OrdinalIgnoreCase))
            throw new FormatException("Paste a command starting with curl.");

        string? url = null, method = null, body = null, contentType = null, user = null, pass = null, bearer = null;
        var headers = new List<SerializableHeader>();
        var head = false;
        var suppressContentType = false;
        var globOff = false;
        for (var i = 1; i < args.Count; i++)
        {
            var arg = args[i];
            string? attached = null;
            if (arg.StartsWith("--", StringComparison.Ordinal) && arg.IndexOf('=') is var equal && equal >= 0)
            {
                attached = arg[(equal + 1)..];
                arg = arg[..equal];
            }
            string Value()
            {
                if (attached != null) return attached;
                if (++i >= args.Count) throw new FormatException("A cURL option is missing a value.");
                return args[i];
            }
            void SetUrl(string value)
            {
                if (url != null) throw new FormatException("Import one URL at a time.");
                _ = RequestWorkspace.ParseHttp(value);
                if (!globOff && (value.Contains('{') || value.Contains('}') ||
                    Regex.IsMatch(value, @"\[[^]]+-[^]]+\]")))
                    throw new FormatException("URL globbing is not supported.");
                url = value;
            }
            void SetBody(string value)
            {
                if (body != null) throw new FormatException("Import a single inline body at a time.");
                body = value;
            }

            switch (arg)
            {
                case "--":
                    SetUrl(Value());
                    if (i != args.Count - 1) throw new FormatException("Import one URL at a time.");
                    break;
                case "-g": case "--globoff":
                    if (attached != null) throw new FormatException("Unexpected option value.");
                    globOff = true;
                    break;
                case "-q": case "--disable":
                    if (attached != null) throw new FormatException("Unexpected option value.");
                    break;

                case "-X": case "--request":
                    if (method != null) throw new FormatException("Specify the HTTP method only once.");
                    method = Value();
                    if (!Regex.IsMatch(method, @"\A[A-Za-z0-9!#$%&'*+.^_~|-]+\z"))
                        throw new FormatException("Invalid HTTP method.");
                    break;
                case "--url":
                    SetUrl(Value());
                    break;
                case "-H": case "--header":
                    var h = Value();
                    var colon = h.IndexOf(':');
                    if (colon < 1 || h.Any(char.IsControl))
                        throw new FormatException("Use inline headers in Name: value format.");
                    var name = h[..colon];
                    if (!Regex.IsMatch(name, @"\A[A-Za-z0-9!#$%&'*+.^_~|-]+\z"))
                        throw new FormatException("Invalid header name.");
                    var val = h[(colon + 1)..].Trim();
                    if (val.Length == 0 && !name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
                        throw new FormatException("Suppressing this cURL header is not supported.");
                    if (name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
                    {
                        if (suppressContentType || contentType != null)
                            throw new FormatException("Use one Content-Type header.");
                        if (val.Length == 0) { suppressContentType = true; break; }
                        if (!MediaTypeHeaderValue.TryParse(val, out var type) ||
                            type.CharSet is { } charset && !charset.Trim('"').Equals("utf-8", StringComparison.OrdinalIgnoreCase))
                            throw new FormatException("Use a single Content-Type with UTF-8 for inline text.");
                        contentType = val;
                    }
                    else if (name.Equals("Host", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase))
                        throw new FormatException("Host and transport framing headers are not imported.");
                    else if (name.Equals("Authorization", StringComparison.OrdinalIgnoreCase))
                    {
                        if (bearer != null || user != null)
                            throw new FormatException("Use one authentication option.");
                        if (val.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) bearer = val[7..];
                        else if (val.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
                        {
                            string decoded;
                            try { decoded = new UTF8Encoding(false, true).GetString(Convert.FromBase64String(val[6..])); }
                            catch (Exception ex) when (ex is FormatException or DecoderFallbackException)
                            { throw new FormatException("Invalid UTF-8 Basic credentials."); }
                            var split = decoded.IndexOf(':');
                            if (split <= 0) throw new FormatException("Invalid Basic credentials.");
                            user = decoded[..split];
                            pass = decoded[(split + 1)..];
                        }
                        else throw new FormatException("Only Bearer or Basic Authorization headers are imported.");
                    }
                    else
                    {
                        if (headers.Any(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                            throw new FormatException("Repeated cURL headers are not supported.");
                        headers.Add(new() { Name = name, Value = val });
                    }
                    break;
                case "--data-raw":
                    SetBody(Value());
                    break;
                case "-d": case "--data": case "--data-binary":
                    var data = Value();
                    if (data.StartsWith('@')) throw new FormatException("File and stdin uploads are not imported.");
                    SetBody(data);
                    break;
                case "--json":
                    var json = Value();
                    if (json.StartsWith('@')) throw new FormatException("File and stdin uploads are not imported.");
                    SetBody(json);
                    contentType ??= "application/json";
                    if (!headers.Any(x => x.Name.Equals("Accept", StringComparison.OrdinalIgnoreCase)))
                        headers.Add(new() { Name = "Accept", Value = "application/json" });
                    break;
                case "-u": case "--user":
                    var credentials = Value();
                    var separator = credentials.IndexOf(':');
                    if (user != null || bearer != null || separator <= 0)
                        throw new FormatException("Use one inline username:password pair or a Bearer header.");
                    user = credentials[..separator];
                    pass = credentials[(separator + 1)..];
                    break;
                case "-I": case "--head":
                    if (attached != null) throw new FormatException("Unexpected option value.");
                    head = true;
                    break;
                case "-s": case "--silent": case "-S": case "--show-error": case "-sS": case "-i": case "--include":
                    if (attached != null) throw new FormatException("Unexpected option value.");
                    break; // cURL output only
                default:
                    if (arg.StartsWith('-')) throw new FormatException("Unsupported cURL option. Import only an inline HTTP request.");
                    SetUrl(arg);
                    break;
            }
        }
        if (url == null || head && (body != null || method != null && method != "HEAD"))
            throw new FormatException("Provide one URL and compatible method and body options.");
        return new(method ?? (head ? "HEAD" : body != null ? "POST" : "GET"), url,
            suppressContentType ? "None" : contentType ?? (body == null ? "None" : "application/x-www-form-urlencoded"),
            body ?? "", headers, user, pass, bearer);
    }

    private static List<string> Tokenize(string command)
    {
        var items = new List<string>();
        var token = new StringBuilder();
        var quote = '\0';
        var started = false;
        void Finish()
        {
            if (started) items.Add(token.ToString());
            token.Clear();
            started = false;
        }
        for (int i = 0; i < command.Length; i++)
        {
            var ch = command[i];
            if (ch == '\\' && quote != '\'')
            {
                if (++i == command.Length) throw new FormatException("Incomplete cURL escape.");
                var next = command[i];
                if (next == '\r' && i + 1 < command.Length && command[i + 1] == '\n') { i++; continue; }
                if (next == '\n') continue;
                if (quote == '"' && next is not ('"' or '\\' or '$' or '\x60'))
                    token.Append('\\');
                token.Append(next);
                started = true;
                continue;
            }
            if (quote != '\0')
            {
                if (ch == quote) quote = '\0';
                else if (quote == '"' && ch is '$' or '\x60')
                    throw new FormatException("Shell substitutions are not supported.");
                else token.Append(ch);
                continue;
            }
            if (ch is '\'' or '"') { quote = ch; started = true; continue; }
            if (ch is '$' or '\x60' or ';' or '|' or '&' or '<' or '>' or '(' or ')' ||
                ch == '#' && !started)
                throw new FormatException("Shell commands and substitutions are not supported.");
            if (char.IsWhiteSpace(ch)) { Finish(); continue; }
            token.Append(ch);
            started = true;
        }
        if (quote != '\0') throw new FormatException("Unclosed quotation mark in cURL command.");
        Finish();
        return items;
    }
}
