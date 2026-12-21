using System;
using System.Buffers;
using System.Text;
using System.Diagnostics.Contracts;
using System.Runtime.CompilerServices;

namespace Soenneker.Extensions.Uri;

/// <summary>
/// Represents the uri extension.
/// </summary>
public static class UriExtension
{
    /// <summary>
    /// Returns a new URI in which the last path segment of the specified URI is replaced with the given replacement
    /// string.
    /// </summary>
    /// <remarks>The replacement is escaped as one path segment. The query and fragment components of the original URI,
    /// if present, are preserved. This method does not modify the original URI instance.</remarks>
    /// <param name="uri">The source URI whose last path segment is to be replaced. Must be an absolute URI.</param>
    /// <param name="replacement">The string to use as the new last path segment. Cannot be null.</param>
    /// <returns>A new absolute URI with the last path segment replaced by the specified replacement string. If the original URI
    /// has no path, the replacement is appended as the first path segment.</returns>
    /// <exception cref="UriFormatException">The replacement is <c>.</c> or <c>..</c>, which would be canonicalized as path navigation.</exception>
    [Pure, MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static System.Uri ReplaceLastSegment(this System.Uri uri, string replacement)
    {
        ArgumentNullException.ThrowIfNull(uri);
        ArgumentNullException.ThrowIfNull(replacement);

        if (replacement is "." or "..")
            throw new UriFormatException("A dot-only replacement cannot be represented as a safe URI path segment.");

        int first = replacement.AsSpan().IndexOfAnyExcept(_unreserved);
        if (first < 0)
            return ReplaceSegment(uri, replacement);

        return ReplaceEscapedSegment(uri, replacement, first);
    }

    private static readonly SearchValues<char> _unreserved =
        SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-._~");

    private static System.Uri ReplaceEscapedSegment(System.Uri uri, string replacement, int first)
    {
        const string hex = "0123456789ABCDEF";
        const int stackLimit = 128;
        // Bound scratch storage for inputs outside the URI length limit.
        if (replacement.Length > 65_535)
            return ReplaceSegment(uri, System.Uri.EscapeDataString(replacement));

        int end = replacement.Length;
        if (end - first > stackLimit)
            end = first + replacement.AsSpan(first).LastIndexOfAnyExcept(_unreserved) + 1;

        ReadOnlySpan<char> middle = replacement.AsSpan(first, end - first);
        // A UTF-16 code unit needs at most three UTF-8 bytes. Each byte can expand to %XX.
        int maxBytes = middle.Length <= stackLimit / 3 ? middle.Length * 3 : Encoding.UTF8.GetByteCount(middle);
        int capacity = first + maxBytes * 3 + (replacement.Length - end);
        byte[]? rentedBytes = null;
        char[]? rentedChars = null;
        try
        {
            Span<byte> bytes = maxBytes <= stackLimit ? stackalloc byte[stackLimit] : (rentedBytes = ArrayPool<byte>.Shared.Rent(maxBytes));
            Span<char> buffer = capacity <= stackLimit * 3 ? stackalloc char[stackLimit * 3] : (rentedChars = ArrayPool<char>.Shared.Rent(capacity));
            int count = Encoding.UTF8.GetBytes(middle, bytes);
            replacement.AsSpan(0, first).CopyTo(buffer);
            int pos = first;
            foreach (byte b in bytes[..count])
            {
                if (_unreserved.Contains((char)b))
                    buffer[pos++] = (char)b;
                else
                {
                    buffer[pos++] = '%';
                    buffer[pos++] = hex[b >> 4];
                    buffer[pos++] = hex[b & 15];
                }
            }

            replacement.AsSpan(end).CopyTo(buffer[pos..]);
            return ReplaceSegment(uri, buffer[..(pos + replacement.Length - end)]);
        }
        finally
        {
            if (rentedChars is not null)
                ArrayPool<char>.Shared.Return(rentedChars, clearArray: true);
            if (rentedBytes is not null)
                ArrayPool<byte>.Shared.Return(rentedBytes, clearArray: true);
        }
    }

    private static System.Uri ReplaceSegment(System.Uri uri, ReadOnlySpan<char> escapedReplacement)
    {
        // absoluteUri includes query/fragment
        string s = uri.AbsoluteUri;
        ReadOnlySpan<char> span = s.AsSpan();

        int suffixStart = GetSuffixStart(span); // start of ?/# or end
        int end = TrimTrailingSlash(span, suffixStart);

        // Find authority/path boundary
        int firstPathSlash = GetFirstPathSlash(span);

        if (firstPathSlash < 0)
        {
            // No path at all: insert "/{replacement}" before suffix
            string result = string.Concat(span[..suffixStart], "/", escapedReplacement, span[suffixStart..]);
            return new System.Uri(result, UriKind.Absolute);
        }

        // Find last slash (within [0..end))
        int lastSlash = span.Slice(0, end)
                            .LastIndexOf('/');

        // Safety fallback (shouldn’t happen for absolute URIs, but keep it cheap)
        if (lastSlash < 0)
        {
            string result = string.Concat(s, "/", escapedReplacement);
            return new System.Uri(result, UriKind.Absolute);
        }

        // If lastSlash lands before the first path slash, treat as root (replace empty segment at "/")
        if (lastSlash < firstPathSlash)
            lastSlash = firstPathSlash;

        int beforeLen = lastSlash + 1; // include slash
        if (beforeLen <= suffixStart && span[beforeLen..suffixStart].SequenceEqual(escapedReplacement) &&
            string.Equals(uri.OriginalString, s, StringComparison.Ordinal))
            return uri;

        string result2 = string.Concat(span[..beforeLen], escapedReplacement, span[suffixStart..]);
        return new System.Uri(result2, UriKind.Absolute);
    }

    /// <summary>
    /// Removes the final path segment from an absolute URI while preserving its query string and fragment.
    /// </summary>
    /// <param name="uri">The destination URI.</param>
    /// <returns>A URI without its final path segment.</returns>
    [Pure, MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static System.Uri RemoveLastSegment(this System.Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);

        string s = uri.AbsoluteUri;
        ReadOnlySpan<char> span = s.AsSpan();

        int suffixStart = GetSuffixStart(span);
        int end = TrimTrailingSlash(span, suffixStart);

        // Find authority/path boundary
        int firstPathSlash = GetFirstPathSlash(span);
        if (firstPathSlash < 0)
            return uri; // no path

        int lastSlash = span.Slice(0, end)
                            .LastIndexOf('/');
        if (lastSlash < 0)
            return uri;

        // If lastSlash lands before the path, there are no path segments to remove
        if (lastSlash < firstPathSlash)
            return uri;

        int beforeLen = lastSlash + 1; // keep trailing slash
        if (beforeLen == suffixStart)
            return uri;

        string result = string.Concat(span[..beforeLen], span[suffixStart..]);
        return new System.Uri(result, UriKind.Absolute);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int GetSuffixStart(ReadOnlySpan<char> span)
    {
        int i = span.IndexOfAny('?', '#');
        return i < 0 ? span.Length : i;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int TrimTrailingSlash(ReadOnlySpan<char> span, int suffixStart)
    {
        int end = suffixStart;
        if (end > 0 && span[end - 1] == '/')
            end--;
        return end;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int GetFirstPathSlash(ReadOnlySpan<char> span)
    {
        // Find "://"
        // AbsoluteUri normalizes the scheme to lowercase.
        if (span.StartsWith("https://", StringComparison.Ordinal))
        {
            int slash = span[8..].IndexOf('/');
            return slash < 0 ? -1 : slash + 8;
        }

        int schemeSep = span.IndexOf("://".AsSpan());
        if (schemeSep < 0)
            return -1;

        int authorityStart = schemeSep + 3;
        int firstPathSlash = span.Slice(authorityStart)
                                 .IndexOf('/');
        return firstPathSlash < 0 ? -1 : authorityStart + firstPathSlash;
    }
}
