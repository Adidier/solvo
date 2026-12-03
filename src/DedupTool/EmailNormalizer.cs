using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace DedupTool;

/// <summary>
/// Builds a content key for an email so that copies of the same message collected
/// from different mailboxes (SPEC §3.3) produce the same key even though their raw
/// bytes, and therefore their sha256, differ.
///
/// The key is used only to detect duplicates. It never replaces Document.Sha256,
/// which must still go into the load file's Hash column unchanged (SPEC §5).
///
/// Normalisation is deliberately conservative: a false match suppresses a distinct
/// email from review, which is worse than leaving a duplicate in.
/// </summary>
public static class EmailNormalizer
{
    private static readonly Regex HorizontalWhitespace = new(@"[ \t\f\v]+", RegexOptions.Compiled);
    private static readonly Regex AngleAddress = new(@"<([^<>]+)>", RegexOptions.Compiled);

    /// <summary>
    /// SHA-256 (lowercase hex) over the normalised identity fields of an email.
    /// </summary>
    /// <param name="email">The email document.</param>
    /// <param name="attachmentHashes">sha256 of the email's direct attachments. Order does not matter.</param>
    public static string ComputeKey(Document email, IEnumerable<string> attachmentHashes)
    {
        return HashFields(
            email.EmailFieldsHash ?? ComputeFieldsHash(email),
            string.Join(";", attachmentHashes
                .Select(h => h.Trim().ToLowerInvariant())
                .OrderBy(h => h, StringComparer.Ordinal)));
    }

    /// <summary>
    /// SHA-256 over the email's own normalised identity fields (no attachments).
    /// Computed once when the batch is read so the body can be dropped (SPEC §6.2);
    /// ComputeKey then combines it with the attachment tree.
    /// </summary>
    public static string ComputeFieldsHash(Document email)
    {
        return HashFields(
            NormalizeAddress(email.From),
            string.Join(";", (email.To ?? new List<string>())
                .Select(NormalizeAddress)
                .Where(a => a.Length > 0)
                .Distinct()
                .OrderBy(a => a, StringComparer.Ordinal)),
            NormalizeSubject(email.Subject),
            NormalizeSentDate(email.SentDate),
            NormalizeBody(email.Body));
    }

    private static string HashFields(params string[] parts)
    {
        // Length-prefix every field so values can never run into each other
        // ("ab"+"c" and "a"+"bc" hash differently).
        var sb = new StringBuilder();
        foreach (var p in parts)
        {
            sb.Append(p.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(p).Append('|');
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    /// <summary>"John Smith" &lt;John.Smith@Example.com&gt; → john.smith@example.com</summary>
    public static string NormalizeAddress(string? address)
    {
        if (string.IsNullOrWhiteSpace(address)) return "";
        var text = CleanText(address);
        var match = AngleAddress.Match(text);
        if (match.Success) text = match.Groups[1].Value;
        return text.Trim().Trim('"', '\'').Trim().ToLowerInvariant();
    }

    /// <summary>Collapses whitespace and lowercases. RE:/FW: prefixes are kept: a reply is a different email.</summary>
    public static string NormalizeSubject(string? subject)
    {
        if (subject == null) return "";
        return HorizontalWhitespace.Replace(CleanText(subject).Replace('\n', ' '), " ")
            .Trim()
            .ToLowerInvariant();
    }

    /// <summary>
    /// Same line endings, collapsed spaces, trimmed lines, no trailing blank lines.
    /// Case is preserved: mail transport doesn't change body case, so lowercasing
    /// would only add false matches.
    /// </summary>
    public static string NormalizeBody(string? body)
    {
        if (body == null) return "";
        var lines = CleanText(body)
            .Split('\n')
            .Select(l => HorizontalWhitespace.Replace(l, " ").Trim());
        return string.Join("\n", lines).Trim('\n');
    }

    /// <summary>
    /// ISO 8601 with offset → UTC "yyyy-MM-ddTHH:mm:ssZ" (also the SPEC §5 load-file format).
    /// Fractional seconds are dropped. Empty for null/blank input.
    /// </summary>
    public static string NormalizeSentDate(string? sentDate)
    {
        if (string.IsNullOrWhiteSpace(sentDate)) return "";
        if (!DateTimeOffset.TryParse(sentDate.Trim(), CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var dto))
        {
            throw new FormatException($"Unrecognised sentDate '{sentDate}'.");
        }

        var utc = dto.UtcDateTime;
        utc = utc.AddTicks(-(utc.Ticks % TimeSpan.TicksPerSecond));
        return utc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
    }

    /// <summary>Encoding-level cleanup shared by all text fields.</summary>
    private static string CleanText(string s) => s
        .Normalize(NormalizationForm.FormC)  // é stored as one char or as e + accent → same
        .Replace("﻿", "")               // byte-order mark
        .Replace(' ', ' ')              // non-breaking space
        .Replace("\r\n", "\n")
        .Replace('\r', '\n');
}
