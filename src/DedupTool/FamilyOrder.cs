namespace DedupTool;

/// <summary>
/// Reorders a batch's documents in memory so every family is contiguous:
/// each top-level document (parentId null) is followed by all of its
/// descendants, depth-first (parent before its own attachments).
///
/// Top-level documents are ordered by DocId, and siblings under a parent by
/// DocId, so the result is the same whatever order the input file used.
/// No documents are added, removed, or modified.
/// </summary>
public static class FamilyOrder
{
    public static List<Document> Reorder(IReadOnlyList<Document> documents)
    {
        var ids = new HashSet<string>(documents.Select(d => d.DocId), StringComparer.Ordinal);

        var childrenByParent = documents
            .Where(d => d.ParentId != null && ids.Contains(d.ParentId))
            .ToLookup(d => d.ParentId!, StringComparer.Ordinal);

        var roots = documents
            .Where(d => d.ParentId == null)
            .OrderBy(d => d.DocId, StringComparer.Ordinal);

        var result = new List<Document>(documents.Count);
        var placed = new HashSet<string>(StringComparer.Ordinal);

        foreach (var root in roots)
        {
            // Iterative depth-first walk: deep nesting can't overflow the stack.
            var stack = new Stack<Document>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var d = stack.Pop();
                if (!placed.Add(d.DocId)) continue;   // guards against parentId cycles
                result.Add(d);

                // Push in reverse so the lowest DocId is visited first.
                foreach (var child in childrenByParent[d.DocId]
                             .OrderByDescending(c => c.DocId, StringComparer.Ordinal))
                {
                    stack.Push(child);
                }
            }
        }

        // Anything not reachable from a top-level document (missing parent or a
        // cycle) is kept, at the end, so nothing is silently dropped.
        result.AddRange(documents
            .Where(d => !placed.Contains(d.DocId))
            .OrderBy(d => d.DocId, StringComparer.Ordinal));

        return result;
    }
}
