using System.Text.Json;
using System.Text.Json.Serialization;

namespace DedupTool;

/// <summary>
/// Reads a batch file for SPEC §6.2 scale (about 2M documents, multi-GB JSON).
///
///  - Streams the file instead of loading it into one string. A 2 GB batch
///    exceeds .NET's maximum string length, so File.ReadAllText cannot work.
///  - Compacts each email as soon as it is read: its identity fields
///    (from/to/subject/date/body) are hashed into Document.EmailFieldsHash and
///    then dropped. Bodies are by far the largest part of a batch, and nothing
///    after deduplication needs them (the load file has no body column).
///  - Shares one string instance for repeated short values (custodian, docType),
///    which otherwise cost one allocation per document.
/// </summary>
public static class BatchReader
{
    public static Batch Read(string path)
    {
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        options.Converters.Add(new CompactingDocumentConverter(options));

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 1 << 16, FileOptions.SequentialScan);
        return JsonSerializer.Deserialize<Batch>(stream, options)
               ?? throw new InvalidOperationException("Batch file was empty.");
    }

    /// <summary>Removes the fields only needed for the email key, after computing it.</summary>
    public static void Compact(Document d)
    {
        if (d.DocType == "email")
        {
            d.EmailFieldsHash = EmailNormalizer.ComputeFieldsHash(d);
            d.From = null;
            d.To = null;
            d.Subject = null;
            d.Body = null;
        }
    }

    private sealed class CompactingDocumentConverter : JsonConverter<Document>
    {
        // Same options minus this converter, so reading a Document doesn't recurse.
        private readonly JsonSerializerOptions _inner;
        private readonly Dictionary<string, string> _pool = new(StringComparer.Ordinal);

        public CompactingDocumentConverter(JsonSerializerOptions outer)
        {
            _inner = new JsonSerializerOptions(outer);
        }

        public override Document? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var d = JsonSerializer.Deserialize<Document>(ref reader, _inner);
            if (d == null) return null;
            d.Custodian = Pool(d.Custodian);
            d.DocType = Pool(d.DocType);
            Compact(d);
            return d;
        }

        public override void Write(Utf8JsonWriter writer, Document value, JsonSerializerOptions options) =>
            throw new NotSupportedException();

        private string Pool(string s)
        {
            if (_pool.TryGetValue(s, out var shared)) return shared;
            if (_pool.Count < 10_000) _pool[s] = s;   // bounded: only meant for low-cardinality fields
            return s;
        }
    }
}
