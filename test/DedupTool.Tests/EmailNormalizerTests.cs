using DedupTool;
using Xunit;

namespace DedupTool.Tests;

public class EmailNormalizerTests
{
    private static Document Email(
        string from = "john.smith@example.com",
        string sent = "2024-03-05T14:22:00-05:00",
        string subject = "Q3 budget review",
        string body = "Hi Maria,\n\nThanks,\nJohn",
        params string[] to) => new()
    {
        DocType = "email",
        From = from,
        To = to.Length > 0 ? to.ToList() : new List<string> { "maria.lee@example.com" },
        SentDate = sent,
        Subject = subject,
        Body = body,
    };

    private static readonly string[] NoAttachments = Array.Empty<string>();

    [Fact]
    public void SentItemsAndInboxCopies_FromSampleBatch_HaveSameKey()
    {
        // Mirrors DOC-000001 (jsmith) vs DOC-000009 (mlee): sender case, CRLF, offset vs Z.
        var sent = Email();
        var inbox = Email(from: "John.Smith@example.com", sent: "2024-03-05T19:22:00Z",
            body: "Hi Maria,\r\n\r\nThanks,\r\nJohn");

        Assert.Equal(EmailNormalizer.ComputeKey(sent, NoAttachments),
                     EmailNormalizer.ComputeKey(inbox, NoAttachments));
    }

    [Fact]
    public void ExtraSpacesAndTrailingBlankLines_Ignored()
    {
        var a = Email(body: "Hi  Maria,\t \n\nThanks,\nJohn\n\n");
        var b = Email(body: "Hi Maria,\n\nThanks,\nJohn");

        Assert.Equal(EmailNormalizer.ComputeKey(a, NoAttachments), EmailNormalizer.ComputeKey(b, NoAttachments));
    }

    [Fact]
    public void RecipientOrderCaseAndDisplayName_Ignored()
    {
        var a = Email(to: new[] { "ray.kim@example.com", "Maria.Lee@example.com" });
        var b = Email(to: new[] { "\"Maria Lee\" <maria.lee@example.com>", "ray.kim@example.com" });

        Assert.Equal(EmailNormalizer.ComputeKey(a, NoAttachments), EmailNormalizer.ComputeKey(b, NoAttachments));
    }

    [Fact]
    public void AttachmentOrder_Ignored_ButDifferentAttachments_DifferentKey()
    {
        var e = Email();

        Assert.Equal(EmailNormalizer.ComputeKey(e, new[] { "h1", "h2" }),
                     EmailNormalizer.ComputeKey(e, new[] { "h2", "h1" }));
        Assert.NotEqual(EmailNormalizer.ComputeKey(e, new[] { "h1" }),
                        EmailNormalizer.ComputeKey(e, new[] { "h1", "h2" }));
    }

    [Theory]
    [InlineData("2024-03-06T11:45:00-05:00")]              // same text, different day
    [InlineData("2024-03-05T14:23:00-05:00")]              // one minute later
    public void DifferentSentDate_DifferentKey(string otherDate)
    {
        Assert.NotEqual(EmailNormalizer.ComputeKey(Email(), NoAttachments),
                        EmailNormalizer.ComputeKey(Email(sent: otherDate), NoAttachments));
    }

    [Fact]
    public void BodyCase_IsSignificant()
    {
        Assert.NotEqual(EmailNormalizer.ComputeKey(Email(body: "Approved"), NoAttachments),
                        EmailNormalizer.ComputeKey(Email(body: "APPROVED"), NoAttachments));
    }

    [Fact]
    public void ReplyPrefix_IsSignificant()
    {
        Assert.NotEqual(EmailNormalizer.ComputeKey(Email(subject: "Q3 budget review"), NoAttachments),
                        EmailNormalizer.ComputeKey(Email(subject: "Re: Q3 budget review"), NoAttachments));
    }

    [Fact]
    public void Deduper_SuppressesCrossMailboxEmailCopy()
    {
        var sent = Email();
        sent.DocId = "E1"; sent.Custodian = "jsmith"; sent.Sha256 = "raw1";
        var inbox = Email(from: "John.Smith@example.com", sent: "2024-03-05T19:22:00Z",
            body: "Hi Maria,\r\n\r\nThanks,\r\nJohn");
        inbox.DocId = "E2"; inbox.Custodian = "mlee"; inbox.Sha256 = "raw2";

        var result = Deduper.Run(new Batch { Documents = new() { sent, inbox } });

        Assert.Equal("E1", Assert.Single(result.Rows).DocId);
        Assert.Equal(1, result.Suppressed);
    }

    [Theory]
    [InlineData("2024-03-05T14:22:00-05:00", "2024-03-05T19:22:00Z")]
    [InlineData("2024-03-05T19:22:00Z", "2024-03-05T19:22:00Z")]
    [InlineData("2024-03-05T19:22:00.123+00:00", "2024-03-05T19:22:00Z")]
    [InlineData("2024-03-06T01:30:00+05:30", "2024-03-05T20:00:00Z")]
    [InlineData(null, "")]
    public void NormalizeSentDate_ConvertsToSpecUtcFormat(string? input, string expected)
    {
        Assert.Equal(expected, EmailNormalizer.NormalizeSentDate(input));
    }

    [Fact]
    public void CompactedEmail_WithoutBody_HasSameKeyAsFullEmail()
    {
        // BatchReader drops from/to/subject/body after hashing them (SPEC §6.2 memory).
        // Dedup must give exactly the same answer as with the full email.
        var full = Email(body: "Hi Maria,\r\n\r\nThanks,\r\nJohn");
        var compacted = Email(body: "Hi Maria,\r\n\r\nThanks,\r\nJohn");
        BatchReader.Compact(compacted);

        Assert.Null(compacted.Body);
        Assert.Null(compacted.Subject);
        Assert.Equal(EmailNormalizer.ComputeKey(full, new[] { "h1", "h2" }),
                     EmailNormalizer.ComputeKey(compacted, new[] { "h2", "h1" }));
        Assert.NotEqual(EmailNormalizer.ComputeKey(Email(body: "other"), NoAttachments),
                        EmailNormalizer.ComputeKey(compacted, NoAttachments));
    }
}
