using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace DownloadManagerH.Models;

/// <summary>Local, streaming SHA-256. No remote lookup, file execution or security scanner.</summary>
public static class FileIntegrity
{
    public static bool TryNormalize(string? value, out string expected)
    {
        expected = (value ?? "").Trim().ToUpperInvariant();
        if (expected.Length == 0) return true;
        if (expected.Length != 64) return false;
        foreach (char c in expected)
            if (c is not (>= '0' and <= '9') and not (>= 'A' and <= 'F')) return false;
        return true;
    }

    public static async Task<string> CalculateAsync(string path, CancellationToken token = default)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            128 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, token).ConfigureAwait(false));
    }

    // Only check when a trusted reference was supplied. Blank means not requested, not verified.
    public static async Task<string?> VerifyExpectedAsync(string path, string? expectation, CancellationToken token = default)
    {
        if (!TryNormalize(expectation, out var expected))
            throw new IOException("هش مرجع SHA-256 معتبر نیست؛ باید ۶۴ رقم هگزادسیمال باشد.");
        if (expected.Length == 0) return null;
        var actual = await CalculateAsync(path, token).ConfigureAwait(false);
        if (!string.Equals(actual, expected, StringComparison.Ordinal))
            throw new HashMismatchException(actual);
        return actual;
    }

    public sealed class HashMismatchException : IOException
    {
        public string ActualHash { get; }
        public HashMismatchException(string actualHash) :
            base("هش SHA-256 با مرجع یکسان نیست؛ فایل ناقص یا متفاوت است و در مسیر نهایی ذخیره نشد.")
        {
            ActualHash = actualHash;
        }
    }
}
