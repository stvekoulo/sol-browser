using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Browser.Core;

public enum HashCheckStatus { None, Verified, Mismatch }

public sealed record AnnouncedHash(string Algorithm, byte[] Digest);

/// <summary>
/// Protections d'intégrité pour les téléchargements : vérification de chevauchement à la reprise (même sans ETag),
/// lecture des hachages annoncés par le serveur et détection de pages HTML d'erreur déguisées en fichier binaire.
/// </summary>
public static class DownloadIntegrity
{
    public const int OverlapBytes = 4096;

    private static readonly HashSet<string> TextDocumentExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".htm", ".html", ".xhtml", ".shtml", ".mhtml", ".svg", ".xml", ".txt", ".md", ".css", ".js", ".json", ".php", ".asp", ".aspx"
    };

    public static int OverlapLength(long start, long position) =>
        (int)Math.Min(OverlapBytes, Math.Max(0, position - start));

    public static async Task<byte[]> ReadDiskOverlapAsync(SafeFileHandle handle, long position, int length, CancellationToken ct)
    {
        var expected = new byte[length];
        var read = await RandomAccess.ReadAsync(handle, expected, position - length, ct).ConfigureAwait(false);
        if (read != length) throw new InvalidDataException("Incomplete overlap on disk");
        return expected;
    }

    public static async Task VerifyStreamOverlapAsync(Stream input, byte[] expected, CancellationToken ct)
    {
        var received = new byte[expected.Length];
        var offset = 0;
        while (offset < received.Length)
        {
            var n = await input.ReadAsync(received.AsMemory(offset, received.Length - offset), ct).ConfigureAwait(false);
            if (n == 0) throw new IOException("Connection closed during overlap check");
            offset += n;
        }
        if (!received.AsSpan().SequenceEqual(expected))
            throw new InvalidDataException("Remote file changed since last pause");
    }

    public static bool LooksLikeHtmlError(string mediaType, string? expectedFileName, ReadOnlySpan<byte> head = default)
    {
        var ext = string.IsNullOrWhiteSpace(expectedFileName) ? "" : Path.GetExtension(expectedFileName.Trim());
        if (TextDocumentExtensions.Contains(ext)) return false;
        var mime = mediaType.Split(';')[0].Trim().ToLowerInvariant();
        if (mime is "text/html" or "application/xhtml+xml") return true;
        if (head.Length == 0 || ext.Length == 0) return false;
        var trimmed = Encoding.ASCII.GetString(head[..Math.Min(head.Length, 256)]).TrimStart();
        return trimmed.StartsWith("<!DOCTYPE html", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("<html", StringComparison.OrdinalIgnoreCase);
    }

    public static bool LooksLikeJsonError(string mediaType, string? expectedFileName) =>
        Path.GetExtension(expectedFileName?.Trim() ?? "") is { Length: > 0 } ext && !TextDocumentExtensions.Contains(ext)
        && mediaType.EndsWith("json", StringComparison.OrdinalIgnoreCase);

    public static AnnouncedHash? ReadServerHash(HttpResponseMessage response)
    {
        if (TryHeader(response.Headers, "Repr-Digest", out var repr) && ParseStructuredDigest(repr) is { } structured)
            return structured;
        if (TryHeader(response.Headers, "Digest", out var digest) && ParseLegacyDigest(digest) is { } legacy)
            return legacy;
        // Content-MD5 porte sur le corps envoyé : sur une plage partielle, ce n'est pas l'empreinte du fichier.
        if (response.Content.Headers.ContentMD5 is { Length: 16 } md5
            && (response.Content.Headers.ContentRange is not { } range || (range.From == 0 && range.To == range.Length - 1)))
            return new("MD5", md5);
        // Objet stocké compressé puis livré décompressé : l'empreinte est celle de la version compressée.
        if ((!TryHeader(response.Headers, "x-goog-stored-content-encoding", out var stored) || stored == "identity") && TryHeader(response.Headers, "x-goog-hash", out var goog) && ParseGoogHash(goog) is { } gcs)
            return gcs;
        return null;
    }

    public static async Task<HashCheckStatus> VerifyFileAsync(string path, AnnouncedHash? expected, CancellationToken ct)
    {
        if (expected is null || !File.Exists(path)) return HashCheckStatus.None;
        using HashAlgorithm? hasher = expected.Algorithm switch
        {
            "SHA-256" => SHA256.Create(),
            "SHA-512" => SHA512.Create(),
            "SHA-1" => SHA1.Create(),
            "MD5" => MD5.Create(),
            _ => null,
        };
        if (hasher is null) return HashCheckStatus.None;
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 128 << 10, true);
        var actual = await hasher.ComputeHashAsync(stream, ct).ConfigureAwait(false);
        return actual.AsSpan().SequenceEqual(expected.Digest) ? HashCheckStatus.Verified : HashCheckStatus.Mismatch;
    }

    private static bool TryHeader(HttpHeaders headers, string name, out string value)
    {
        if (headers.TryGetValues(name, out var values))
        {
            value = string.Join(",", values);
            return value.Length > 0;
        }
        value = "";
        return false;
    }

    private static AnnouncedHash? ParseStructuredDigest(string header)
    {
        foreach (var part in header.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0) continue;
            var name = part[..eq].Trim().ToLowerInvariant();
            var raw = part[(eq + 1)..].Trim();
            if (raw.Length < 3 || raw[0] != ':' || raw[^1] != ':') continue;
            if (DecodeHash(name, raw[1..^1]) is { } parsed) return parsed;
        }
        return null;
    }

    private static AnnouncedHash? ParseLegacyDigest(string header)
    {
        foreach (var part in header.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0) continue;
            if (DecodeHash(part[..eq].Trim().ToLowerInvariant(), part[(eq + 1)..].Trim()) is { } parsed) return parsed;
        }
        return null;
    }

    private static AnnouncedHash? ParseGoogHash(string header)
    {
        foreach (var part in header.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (part.StartsWith("md5=", StringComparison.OrdinalIgnoreCase) && DecodeHash("md5", part[4..].Trim()) is { } parsed)
                return parsed;
        return null;
    }

    private static AnnouncedHash? DecodeHash(string name, string base64)
    {
        var (algo, expectedLen) = name switch
        {
            "sha-256" or "sha256" => ("SHA-256", 32),
            "sha-512" or "sha512" => ("SHA-512", 64),
            "sha-1" or "sha1" or "sha" => ("SHA-1", 20),
            "md5" => ("MD5", 16),
            _ => ("", 0),
        };
        if (expectedLen == 0) return null;
        try
        {
            var bytes = Convert.FromBase64String(base64);
            return bytes.Length == expectedLen ? new(algo, bytes) : null;
        }
        catch (FormatException) { return null; }
    }
}
