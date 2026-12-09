using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using ApiTester.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ApiTester.Services;

public sealed record CollectionNode(string Name, string? RelativePath, IReadOnlyList<CollectionNode> Children)
{
    public bool IsRequest => RelativePath != null;
}

internal sealed record CollectionRequest(HttpRequestPersistentDataModel Data, byte[] Hash);

internal sealed class RequestCollection
{
    internal const string Extension = ".request.json";
    private const int MaxFileSize = 4 * 1024 * 1024;
    private static readonly EnumerationOptions ScanOptions = new()
    {
        AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System,
        IgnoreInaccessible = true
    };
    public string Root { get; }

    internal RequestCollection(string root)
    {
        Root = Path.GetFullPath(root);
        if (!Directory.Exists(Root)) throw new DirectoryNotFoundException();
        RejectLink(Root);
    }

    internal IReadOnlyList<CollectionNode> Scan(string filter)
    {
        int entries = 0;
        var query = filter.Trim();
        return Visit(Root, 0).ToArray();

        IEnumerable<CollectionNode> Visit(string directory, int depth)
        {
            if (depth > 24) yield break;
            foreach (var child in Directory.EnumerateDirectories(directory, "*", ScanOptions).Order(StringComparer.OrdinalIgnoreCase))
            {
                if (++entries > 10000) throw new IOException("This collection is too large. Open a narrower folder.");
                if (Path.GetFileName(child).StartsWith('.')) continue;
                var descendants = Visit(child, depth + 1).ToArray();
                if (descendants.Length > 0) yield return new(Path.GetFileName(child), null, descendants);
            }
            foreach (var file in Directory.EnumerateFiles(directory, "*" + Extension, ScanOptions).Order(StringComparer.OrdinalIgnoreCase))
            {
                if (++entries > 10000) throw new IOException("This collection is too large. Open a narrower folder.");
                var name = Path.GetFileName(file);
                if (name.StartsWith('.') || !name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)) continue;
                var relative = Path.GetRelativePath(Root, file).Replace(Path.DirectorySeparatorChar, '/');
                if (relative.Contains(query, StringComparison.OrdinalIgnoreCase))
                    yield return new(name[..^Extension.Length], relative, []);
            }
        }
    }

    internal async Task<CollectionRequest> ReadAsync(string relative)
    {
        var path = ResolvePath(relative);
        var bytes = await ReadBytesAsync(path);
        var json = JObject.Parse(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'));
        if (json.GetValue(nameof(HttpRequestPersistentDataModel.Url), StringComparison.OrdinalIgnoreCase)?.Type != JTokenType.String ||
            json.GetValue(nameof(HttpRequestPersistentDataModel.HttpMethod), StringComparison.OrdinalIgnoreCase)?.Type != JTokenType.String)
            throw new FormatException("This file is not an ApiTester request.");
        var result = json.ToObject<HttpRequestPersistentDataModel>() ??
            throw new FormatException("This file is not an ApiTester request.");
        return new(result, SHA256.HashData(bytes));
    }

    internal async Task SaveAsync(string relative, HttpRequestPersistentDataModel data, byte[]? expectedHash)
    {
        var path = ResolvePath(relative, allowNew: true);
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        var json = JsonConvert.SerializeObject(data, Formatting.Indented) + "\n";
        if (Encoding.UTF8.GetByteCount(json) > MaxFileSize) throw new IOException("The request file is too large.");
        var temporary = Path.Combine(directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await stream.WriteAsync(Encoding.UTF8.GetBytes(json));
            }

            // Refresh path/link checks and protect against replacing a file changed since opening.
            _ = ResolvePath(relative, allowNew: true);
            if (expectedHash != null)
            {
                var current = SHA256.HashData(await ReadBytesAsync(path));
                if (!current.AsSpan().SequenceEqual(expectedHash))
                    throw new IOException("This request changed on disk. Reopen it before updating.");
            }
            File.Move(temporary, path, overwrite: expectedHash != null);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    internal static string NormalizeNewName(string input)
    {
        var name = input.Trim();
        return name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)
            ? name[..^Extension.Length] + Extension : name + Extension;
    }

    private static async Task<byte[]> ReadBytesAsync(string path)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length is > MaxFileSize or < 1) throw new IOException("The request file is empty or too large.");
        var bytes = new byte[stream.Length];
        await stream.ReadExactlyAsync(bytes);
        return bytes;
    }

    private string ResolvePath(string relative, bool allowNew = false)
    {
        if (string.IsNullOrWhiteSpace(relative) || relative.Length > 1024 ||
            !relative.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
            throw new FormatException("Use a request name such as Orders/List.request.json.");
        RejectLink(Root);
        var path = Root;
        var segments = relative.Split('/');
        foreach (var part in segments)
        {
            if (part.Length == 0 || part.StartsWith('.') || part.EndsWith('.') || part.EndsWith(' ') ||
                part.Any(ch => char.IsControl(ch) || ch is '\\' or ':' or '<' or '>' or '|' or '"' or '?' or '*') ||
                IsReservedName(part))
                throw new FormatException("Use folder and file names without leading dots or special characters.");
            path = Path.Combine(path, part);
            if (!allowNew || File.Exists(path) || Directory.Exists(path) ||
                new FileInfo(path).LinkTarget != null) RejectLink(path);
        }
        return path;
    }

    private static bool IsReservedName(string name)
    {
        var prefix = name.Split('.')[0].ToUpperInvariant();
        return prefix is "CON" or "PRN" or "AUX" or "NUL" ||
            prefix.Length == 4 && prefix[3] is >= '1' and <= '9' &&
            (prefix.StartsWith("COM", StringComparison.Ordinal) || prefix.StartsWith("LPT", StringComparison.Ordinal));
    }

    private static void RejectLink(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Symbolic links and junctions are not opened as collection files.");
    }
}
