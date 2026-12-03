using System.Text;

namespace DedupTool;

/// <summary>
/// Writes the load file consumed by the review platform ingest job.
/// Column order is fixed. Do not change without coordinating with the ingest team.
/// </summary>
public static class LoadFileWriter
{
    public const string Header = "DocID,FamilyID,ParentID,Custodian,DocType,FileName,SentDate,Hash";
    private static readonly char[] SpecialChars = { ',', '"', '\r', '\n' };

    public static string ToCsv(IEnumerable<LoadFileRow> rows)
    {
        var sw = new StringWriter();
        WriteTo(sw, rows);
        return sw.ToString();
    }

    private static void WriteTo(TextWriter w, IEnumerable<LoadFileRow> rows)
    {
        // Ingest job expects LF line endings regardless of platform.
        w.Write(Header);
        w.Write('\n');
        foreach (var r in rows)
        {
            w.Write(string.Join(",",
                Escape(r.DocId), Escape(r.FamilyId), Escape(r.ParentId), Escape(r.Custodian),
                Escape(r.DocType), Escape(r.FileName), Escape(r.SentDate), Escape(r.Hash)));
            w.Write('\n');
        }
    }

    public static string Escape(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        if (value.IndexOfAny(SpecialChars) < 0) return value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
    
    public static void Write(string path, IEnumerable<LoadFileRow> rows)
    {
        // Streamed, not built as one string: 2M rows (SPEC §6.2). UTF-8 without BOM,
        // same bytes as File.WriteAllText produced before.
        using var w = new StreamWriter(path, append: false, new UTF8Encoding(false), bufferSize: 1 << 16);
        WriteTo(w, rows);
    }
}
