using DedupTool;
using Xunit;

namespace DedupTool.Tests;

public class FamilyOrderTests
{
    private static Document Doc(string id, string? parent = null) => new()
    {
        DocId = id, ParentId = parent, DocType = parent == null ? "email" : "attachment",
    };

    private static string[] Ids(IEnumerable<Document> docs) => docs.Select(d => d.DocId).ToArray();

    [Fact]
    public void ScatteredFamilies_BecomeContiguous_ParentFirst()
    {
        var input = new[]
        {
            Doc("A2", "E1"), Doc("E2"), Doc("B1", "E2"), Doc("E1"), Doc("A1", "E1"),
        };

        Assert.Equal(new[] { "E1", "A1", "A2", "E2", "B1" }, Ids(FamilyOrder.Reorder(input)));
    }

    [Fact]
    public void NestedAttachments_FollowTheirOwnParent()
    {
        // E1 -> FWD (attached email) -> PDF ; E1 -> XLS
        var input = new[] { Doc("PDF", "FWD"), Doc("XLS", "E1"), Doc("FWD", "E1"), Doc("E1") };

        Assert.Equal(new[] { "E1", "FWD", "PDF", "XLS" }, Ids(FamilyOrder.Reorder(input)));
    }

    [Fact]
    public void SameResult_WhateverTheInputOrder()
    {
        var docs = new[] { Doc("E1"), Doc("A1", "E1"), Doc("E2"), Doc("L1"), Doc("B1", "E2") };

        Assert.Equal(Ids(FamilyOrder.Reorder(docs)), Ids(FamilyOrder.Reorder(docs.Reverse().ToArray())));
    }

    [Fact]
    public void NothingDropped_OrphanKeptAtEnd()
    {
        var input = new[] { Doc("ORPHAN", "MISSING"), Doc("E1"), Doc("A1", "E1") };

        var result = FamilyOrder.Reorder(input);

        Assert.Equal(new[] { "E1", "A1", "ORPHAN" }, Ids(result));
    }

    // ---- Deduper family rule: an added parent brings all its children ----

    private static Document File(string id, string hash, string? parent = null, string type = "attachment") => new()
    {
        DocId = id, ParentId = parent, DocType = type, Custodian = "jsmith", FileName = id, Sha256 = hash,
    };

    private static Document Mail(string id, string subject) => new()
    {
        DocId = id, DocType = "email", Custodian = "jsmith", FileName = id + ".eml", Sha256 = "raw-" + id,
        SentDate = "2024-03-06T09:10:00-05:00", From = "john.smith@example.com",
        To = new() { "ray.kim@example.com" }, Subject = subject, Body = subject,
    };

    private static string[] DedupIds(params Document[] docs) =>
        Ids(Deduper.Run(new Batch { Documents = FamilyOrder.Reorder(docs) }).Rows.Select(r =>
            new Document { DocId = r.DocId }));

    [Fact]
    public void Ingest4471_AddedEmail_KeepsAttachmentAlreadySeenElsewhere()
    {
        // Mirrors DOC-000003 / DOC-000005: same vendor-report.pdf on two different emails.
        var ids = DedupIds(
            Mail("E1", "Q3 budget review"), File("A1", "pdf", "E1"),
            Mail("E2", "FW: vendor report"), File("A2", "pdf", "E2"));

        Assert.Equal(new[] { "E1", "A1", "E2", "A2" }, ids);
    }

    [Fact]
    public void AddedEmail_KeepsNestedAttachmentsAlreadySeenElsewhere()
    {
        // E2 -> FWD (attached email) -> PDF, where PDF also sits on E1.
        var ids = DedupIds(
            Mail("E1", "first"), File("A1", "pdf", "E1"),
            Mail("E2", "second"), File("FWD", "fwd", "E2"), File("PDF", "pdf", "FWD"));

        Assert.Equal(new[] { "E1", "A1", "E2", "FWD", "PDF" }, ids);
    }

    [Fact]
    public void SentDate_IsUtc_AndAttachmentsAtAnyDepthCarryTopLevelEmailDate()
    {
        var batch = new Batch
        {
            Documents = FamilyOrder.Reorder(new[]
            {
                Mail("E1", "x"),                       // 2024-03-06T09:10:00-05:00
                File("FWD", "fwd", "E1"),              // attached email: no sentDate of its own
                File("PDF", "pdf", "FWD"),
                File("L1", "h", type: "loose"),
            }),
        };

        var rows = Deduper.Run(batch).Rows.ToDictionary(r => r.DocId);

        Assert.Equal("2024-03-06T14:10:00Z", rows["E1"].SentDate);
        Assert.Equal("2024-03-06T14:10:00Z", rows["FWD"].SentDate);
        Assert.Equal("2024-03-06T14:10:00Z", rows["PDF"].SentDate);
        Assert.Equal("", rows["L1"].SentDate);
    }

    [Fact]
    public void LooseDuplicate_StillSuppressed()
    {
        var ids = DedupIds(File("L1", "h", type: "loose"), File("L2", "h", type: "loose"));

        Assert.Equal(new[] { "L1" }, ids);
    }

    [Fact]
    public void ChildBeforeParent_FailsWithClearError()
    {
        var batch = new Batch { Documents = new() { File("A1", "h", "E1"), Mail("E1", "x") } };

        var ex = Assert.Throws<InvalidOperationException>(() => Deduper.Run(batch));
        Assert.Contains("FamilyOrder.Reorder", ex.Message);
    }

    [Fact]
    public void DocumentsAreNotModified()
    {
        var a1 = Doc("A1", "E1");
        var input = new[] { a1, Doc("E1") };

        var result = FamilyOrder.Reorder(input);

        Assert.Same(a1, result[1]);
        Assert.Equal("E1", a1.ParentId);
        Assert.Equal(new[] { "A1", "E1" }, Ids(input));   // input list untouched
    }
}
