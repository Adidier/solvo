using System.Text.Json;
using DedupTool;
using Xunit;

namespace DedupTool.Tests;

/// <summary>
/// Runs the real CLI entry point on data/batch-sample.json (the INGEST-4471 repro) and
/// compares the load file with Data/batch-sample.expected.csv.
///
/// Expected vs the old tool's output (data/current-tool-output.csv):
///  - DOC-000005 is kept: FW vendor report keeps its PDF (INGEST-4471, SPEC §3.5).
///  - DOC-000009..011 are suppressed as one family: mlee's copy of DOC-000001 (SPEC §3.3).
///  - SentDate is UTC "yyyy-MM-ddTHH:mm:ssZ" (SPEC §5).
/// </summary>
public class SampleBatchEndToEndTests : IDisposable
{
    private static readonly string DataDir = Path.Combine(AppContext.BaseDirectory, "Data");
    private static readonly string SampleBatch = Path.Combine(DataDir, "batch-sample.json");
    private static readonly string ExpectedCsv = Path.Combine(DataDir, "batch-sample.expected.csv");

    private readonly string _tempDir = Directory.CreateTempSubdirectory("dedup-e2e-").FullName;

    public void Dispose() => Directory.Delete(_tempDir, recursive: true);

    [Fact]
    public void SampleBatch_ProducesExpectedLoadFile()
    {
        var (exitCode, summary, csv) = RunTool(SampleBatch);

        Assert.Equal(0, exitCode);
        Assert.Equal("batch-sample: 16 documents in, 12 out, 4 suppressed as duplicates.", summary); // §6.3
        Assert.DoesNotContain("\r", csv); // ingest job expects LF

        var expected = File.ReadAllText(ExpectedCsv).Replace("\r\n", "\n");
        var expectedLines = expected.TrimEnd('\n').Split('\n');
        var actualLines = csv.TrimEnd('\n').Split('\n');

        // §5: header is fixed; row order is not significant.
        Assert.Equal(expectedLines[0], actualLines[0]);
        var missing = expectedLines.Skip(1).Except(actualLines.Skip(1)).ToList();
        var unexpected = actualLines.Skip(1).Except(expectedLines.Skip(1)).ToList();
        Assert.True(missing.Count == 0 && unexpected.Count == 0,
            "Load file differs from expected.\nMissing rows:\n  " + string.Join("\n  ", missing) +
            "\nUnexpected rows:\n  " + string.Join("\n  ", unexpected));
        Assert.Equal(expectedLines.Length, actualLines.Length); // no duplicated rows
    }

    [Theory]
    [InlineData("reversed")]
    [InlineData("shuffled")]
    public void SampleBatch_InputOrderDoesNotChangeLoadFile(string order)
    {
        // §6.1: same batch, any document order → same load file (byte for byte).
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var batch = JsonSerializer.Deserialize<Batch>(File.ReadAllText(SampleBatch), options)!;
        batch.Documents = order == "reversed"
            ? Enumerable.Reverse(batch.Documents).ToList()
            : batch.Documents.OrderBy(_ => Random.Shared.Next()).ToList();

        var reordered = Path.Combine(_tempDir, $"batch-{order}.json");
        File.WriteAllText(reordered, JsonSerializer.Serialize(batch));

        var (_, _, original) = RunTool(SampleBatch);
        var (exitCode, _, actual) = RunTool(reordered);

        Assert.Equal(0, exitCode);
        Assert.Equal(original, actual);
    }

    private (int ExitCode, string Summary, string Csv) RunTool(string batchPath)
    {
        var outPath = Path.Combine(_tempDir, Guid.NewGuid().ToString("N") + ".csv");
        var stdout = new StringWriter();
        var previous = Console.Out;
        Console.SetOut(stdout);
        int exitCode;
        try
        {
            exitCode = Program.Main(new[] { batchPath, outPath });
        }
        finally
        {
            Console.SetOut(previous);
        }
        return (exitCode, stdout.ToString().Trim(), File.ReadAllText(outPath));
    }
}
