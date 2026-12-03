using DedupTool;
using Xunit;

namespace DedupTool.Tests;

/// <summary>Family-level dedup: a family is produced whole or suppressed whole.</summary>
public class FamilyDedupTests
{
    // Same email content (§3.3 copies), different raw sha256 and custodian per mailbox.
    private static Document Mail(string id, string custodian) => new()
    {
        DocId = id, DocType = "email", Custodian = custodian, FileName = "A.eml", Sha256 = "raw-" + id,
        SentDate = "2024-03-05T14:22:00-05:00", From = "john.smith@example.com",
        To = new() { "maria.lee@example.com" }, Subject = "Q3 budget review", Body = "see attached",
    };

    private static Document Att(string id, string parent, string hash) => new()
    {
        DocId = id, ParentId = parent, DocType = "attachment", Custodian = "c", FileName = hash, Sha256 = hash,
    };

    private static Document Loose(string id, string hash) => new()
    {
        DocId = id, DocType = "loose", Custodian = "c", FileName = id, Sha256 = hash,
    };

    private static DedupResult Run(params Document[] docs) =>
        Deduper.Run(new Batch { Documents = FamilyOrder.Reorder(docs) });

    private static string[] Ids(DedupResult r) => r.Rows.Select(x => x.DocId).ToArray();

    [Fact]
    public void SameEmail_SameAttachments_WholeFamilySuppressed()
    {
        // A{X,Z} and A'{X,Z}: the second is a full duplicate.
        var r = Run(
            Mail("E1", "jsmith"), Att("E1-X", "E1", "x"), Att("E1-Z", "E1", "z"),
            Mail("E2", "mlee"), Att("E2-X", "E2", "x"), Att("E2-Z", "E2", "z"));

        Assert.Equal(new[] { "E1", "E1-X", "E1-Z" }, Ids(r));
        Assert.Equal(3, r.Suppressed);
    }

    [Fact]
    public void SameEmail_DifferentAttachment_ProducedAsCompleteFamily()
    {
        // A{X,Z} and A'{X,W}: A' has a file not covered by A, so A' is produced, and
        // produced intact (X included) because a reviewer opening A' must see every
        // attachment that was on it (SPEC §3.5).
        var r = Run(
            Mail("E1", "jsmith"), Att("E1-X", "E1", "x"), Att("E1-Z", "E1", "z"),
            Mail("E2", "mlee"), Att("E2-W", "E2", "w"), Att("E2-X", "E2", "x"));

        Assert.Equal(new[] { "E1", "E1-X", "E1-Z", "E2", "E2-W", "E2-X" }, Ids(r));
        Assert.Equal(0, r.Suppressed);
    }

    [Fact]
    public void SameEmail_ExtraAttachment_ProducedAsCompleteFamily()
    {
        // A{X} and A'{X,W}
        var r = Run(
            Mail("E1", "jsmith"), Att("E1-X", "E1", "x"),
            Mail("E2", "mlee"), Att("E2-W", "E2", "w"), Att("E2-X", "E2", "x"));

        Assert.Equal(new[] { "E1", "E1-X", "E2", "E2-W", "E2-X" }, Ids(r));
    }

    [Fact]
    public void ThreeCopies_OnlyTheDistinctBundleIsAdded()
    {
        // A{X,Z}, A'{X,W}, A''{X,Z}: A'' duplicates A and is suppressed.
        var r = Run(
            Mail("E1", "jsmith"), Att("E1-X", "E1", "x"), Att("E1-Z", "E1", "z"),
            Mail("E2", "mlee"), Att("E2-W", "E2", "w"), Att("E2-X", "E2", "x"),
            Mail("E3", "rkim"), Att("E3-X", "E3", "x"), Att("E3-Z", "E3", "z"));

        Assert.Equal(new[] { "E1", "E1-X", "E1-Z", "E2", "E2-W", "E2-X" }, Ids(r));
        Assert.Equal(3, r.Suppressed);
    }

    [Fact]
    public void NestedAttachmentDiffers_FamiliesAreDistinct()
    {
        // Same email, same attached FWD bytes on paper, but the file inside differs.
        var r = Run(
            Mail("E1", "jsmith"), Att("E1-F", "E1", "fwd"), Att("E1-P", "E1-F", "pdf1"),
            Mail("E2", "mlee"), Att("E2-F", "E2", "fwd"), Att("E2-P", "E2-F", "pdf2"));

        Assert.Equal(6, r.Rows.Count);
    }

    [Fact]
    public void FamilyId_IsTopLevelDocument_AtAnyDepth()
    {
        var r = Run(Mail("E1", "jsmith"), Att("F", "E1", "fwd"), Att("P", "F", "pdf"));

        Assert.All(r.Rows, row => Assert.Equal("E1", row.FamilyId));
        Assert.Equal("F", r.Rows.Single(x => x.DocId == "P").ParentId);
    }

    [Fact]
    public void LooseFile_NotSuppressedByMatchingAttachment()
    {
        // SPEC §3.1 compares loose files with loose files only.
        var r = Run(Mail("E1", "jsmith"), Att("A", "E1", "h"), Loose("L", "h"));

        Assert.Contains("L", Ids(r));
    }

    [Fact]
    public void KeptFamily_DoesNotDependOnInputOrder()
    {
        var docs = new[]
        {
            Mail("E1", "jsmith"), Att("E1-X", "E1", "x"),
            Mail("E2", "mlee"), Att("E2-X", "E2", "x"),
        };

        Assert.Equal(Ids(Run(docs)), Ids(Run(docs.Reverse().ToArray())));
    }
}
