namespace DedupTool;

/// <summary>
/// Suppresses duplicate families in a batch (SPEC §3).
///
/// The unit of deduplication is the family (SPEC §3.5): an email with its whole
/// attachment tree, or a single loose file. A family is either produced whole or
/// suppressed whole. Consequences:
///  - An attachment is never dropped from an email that is produced, even if the
///    same file was already produced on another email (INGEST-4471).
///  - Copies of the same email from different mailboxes (SPEC §3.3) are suppressed
///    only if their attachments are identical too. If a copy carries a different or
///    extra attachment it is produced as its own complete family.
///
/// Expects documents in family order (FamilyOrder.Reorder). The first family with
/// a given key is kept; because FamilyOrder sorts by DocId, that choice does not
/// depend on input order (SPEC §6.1).
/// </summary>
public static class Deduper
{
    public static DedupResult Run(Batch batch)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var rows = new List<LoadFileRow>();
        var suppressed = 0;

        foreach (var family in Family.Build(batch.Documents))
        {
            if (!seen.Add(family.Key))
            {
                suppressed += family.Members.Count;
                continue;
            }

            // SPEC §5: UTC "YYYY-MM-DDTHH:MM:SSZ"; every member carries the top-level
            // email's date; empty for loose files.
            var sentDate = EmailNormalizer.NormalizeSentDate(family.Root.SentDate);

            foreach (var d in family.Members)
            {
                rows.Add(new LoadFileRow
                {
                    DocId = d.DocId,
                    FamilyId = family.Root.DocId,
                    ParentId = d.ParentId ?? "",
                    Custodian = d.Custodian,
                    DocType = d.DocType,
                    FileName = d.FileName,
                    SentDate = sentDate,
                    Hash = d.Sha256,
                });
            }
        }

        return new DedupResult(rows, suppressed);
    }
}
