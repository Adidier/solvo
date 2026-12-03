namespace DedupTool;

/// <summary>
/// A top-level document plus all of its descendants (SPEC §3.5). A loose file
/// is a family of one. Families are the unit of deduplication: a family is
/// either produced whole or suppressed whole, never partially.
/// </summary>
public sealed class Family
{
    public Document Root { get; }

    /// <summary>Root first, then descendants depth-first (parent before child).</summary>
    public IReadOnlyList<Document> Members { get; }

    /// <summary>
    /// Two families with the same key are duplicates.
    /// Email: normalised content key (SPEC §3.3) over the email and its whole attachment tree.
    /// Loose (or any other top-level type): sha256, namespaced by type, so a loose file only
    /// matches another loose file (SPEC §3.1), never an attachment.
    /// </summary>
    public string Key { get; }

    private Family(Document root, IReadOnlyList<Document> members, string key)
    {
        Root = root;
        Members = members;
        Key = key;
    }

    /// <summary>
    /// Groups documents that are already in family order (FamilyOrder.Reorder) into families.
    /// Throws if a document appears before its parent, or its parent is not in the batch.
    /// </summary>
    public static List<Family> Build(IReadOnlyList<Document> documents)
    {
        var families = new List<Family>();
        List<Document>? current = null;
        var inCurrent = new HashSet<string>(StringComparer.Ordinal);

        foreach (var d in documents)
        {
            if (d.ParentId == null)
            {
                if (current != null) families.Add(Create(current));
                current = new List<Document> { d };
                inCurrent.Clear();
                inCurrent.Add(d.DocId);
                continue;
            }

            if (current == null || !inCurrent.Contains(d.ParentId))
            {
                throw new InvalidOperationException(
                    $"Document '{d.DocId}' appears before its parent '{d.ParentId}', or the parent is missing. " +
                    "Put the batch in family order first (FamilyOrder.Reorder).");
            }

            current.Add(d);
            inCurrent.Add(d.DocId);
        }

        if (current != null) families.Add(Create(current));
        return families;
    }

    private static Family Create(List<Document> members)
    {
        var root = members[0];
        var key = root.DocType == "email"
            ? "email:" + EmailNormalizer.ComputeKey(root, AttachmentPaths(members))
            : root.DocType + ":" + root.Sha256.Trim().ToLowerInvariant();
        return new Family(root, members, key);
    }

    /// <summary>
    /// One entry per descendant: the sha256 chain from the root's direct attachment down to
    /// it ("fwd/pdf"). Two emails only match if their whole attachment trees match, so an
    /// email that carries even one different or extra file is a different family.
    /// </summary>
    private static IEnumerable<string> AttachmentPaths(List<Document> members)
    {
        var byId = members.ToDictionary(m => m.DocId, StringComparer.Ordinal);
        foreach (var m in members.Skip(1))
        {
            var chain = new List<string>();
            for (var d = m; d.ParentId != null; d = byId[d.ParentId])
            {
                chain.Add(d.Sha256.Trim().ToLowerInvariant());
            }
            chain.Reverse();
            yield return string.Join("/", chain);
        }
    }
}
