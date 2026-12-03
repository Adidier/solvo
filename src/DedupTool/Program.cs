using DedupTool;

internal static class Program
{
    public static int Main(string[] args)
    {
        if (args.Length != 2)
        {
            Console.Error.WriteLine("usage: DedupTool <batch.json> <loadfile.csv>");
            return 2;
        }

        // Streams the input and drops email bodies once their key is computed (SPEC §6.2).
        var batch = BatchReader.Read(args[0]);

        // Group families together (top-level doc, then its attachments) before dedup.
        batch.Documents = FamilyOrder.Reorder(batch.Documents);

        var result = Deduper.Run(batch);
        LoadFileWriter.Write(args[1], result.Rows);

        Console.WriteLine($"{batch.BatchId}: {batch.Documents.Count} documents in, {result.Rows.Count} out, {result.Suppressed} suppressed as duplicates.");
        return 0;
    }
}
