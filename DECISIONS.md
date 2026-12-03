# Decisions

Keep this short and honest. Bullet points are fine. We read this before we read your code.

## Where the spec was unclear, contradictory, or silent

For each: what the question was, what you decided, what else you considered, and why you chose as you did. If you asked us instead of deciding, say so.

- **§3.2 vs §3.5: attachment dedup vs intact families.** §3.2 says two attachments with the same sha256 are duplicates. §3.5 says families must be produced intact. Applied literally, is a contradiction!
  - **Decided:** the family is the unit of deduplication. A family (an email and its whole attachment tree, or one loose file) is either produced whole or suppressed whole. An attachment is only suppressed when its entire family is a duplicate.
- **Same email, different attachments.** Example: A{X,Z} from one mailbox and A{X,W} from another. The spec doesn't say what happens.
  - **Decided:** they are different families, and both are produced in full. A{X,W} is produced with X included, even though X was already produced on the first copy.
  - **Considered:** producing the second copy with only W (the "missing" file). Rejected: that is exactly the INGEST-4471 symptom, an email arriving in review without one of its attachments.
  - A third copy A{X,Z} is suppressed, because it matches the first one exactly.
  - The match covers the whole tree, so a different file inside an attached email also makes the families distinct.
- **§3.3: what counts as "the same email".** The schema has no Message-ID.
  - **Decided:** an email's identity is a normalised key built from:
    - `from` and the `to` set (display names removed; case and order ignored)
    - `subject` (whitespace and case only; `RE:`/`FW:` kept, because a reply is a different email)
    - `sentDate` (converted to UTC, to the second)
    - `body` (line endings and whitespace normalised; case kept)
    - the attachment hashes
  - This is deliberately conservative. A false match removes a distinct email from review, which is worse than leaving a duplicate in.
  - **Considered:** from + subject + date only (too many false matches), and a fuzzy body match (not deterministic enough to defend).
- **Which copy is kept.** The first family in DocId order. That makes the result independent of input order (§6.1).
  - **Considered:** preferring the sender's Sent Items copy. Not possible reliably with the fields we have.
- **FamilyID for nested attachments.** Example: a PDF inside an email that is itself attached to an email. The old tool used the direct parent. §5 says "the family's top-level document", so it is now always the root.
- **SentDate for attachments.** Every member of a family carries the root email's date, converted to UTC as `YYYY-MM-DDTHH:MM:SSZ`.
- **Loose file with the same hash as an attachment.** §3.1 and §3.2 only compare like with like. So a loose file is only ever a duplicate of another loose file.
  - The old tool would suppress a loose file whose hash matched an attachment somewhere else in the batch.
- **"Documents suppressed" (§6.3)** counts documents, not families. A suppressed email with two attachments counts as 3.
- **Document before its parent, or missing parent.** §2 says the parent is always present. The tool reorders the batch so each family is together. If a parent is still missing, it fails with a clear error instead of producing an orphan row.


## What I changed and why

The work is three steps, run in this order.

1. **Sanitize (`EmailNormalizer`): makes copies of the same email from different mailboxes comparable (§3.3).**
   - **Why:** each mailbox stores the same email with different raw bytes, so its sha256 can't be used to match copies.
   - **Text cleanup (all fields):** Unicode NFC, byte-order mark removed, non-breaking space → space, CRLF/CR → LF.
   - **Fields:**
     - `from`/`to`: display name removed, lowercased; `to` deduplicated and sorted.
     - `subject`: whitespace collapsed, lowercased. `RE:`/`FW:` are kept.
     - `body`: whitespace collapsed and lines trimmed; case is kept.
     - `sentDate`: UTC, to the second.
   - **Key:** the fields are length-prefixed and hashed with SHA-256.
   - The key is only used for matching. The `Hash` column still gets the raw sha256.
2. **Reorder (`FamilyOrder.Reorder`): puts each family together, parent before child.**
   - **Why:** the input can be in any order, so a parent may come after its attachments.
   - Top-level documents are sorted by DocId, and siblings under each parent by DocId. The walk is depth-first and uses a loop instead of recursion, so deep nesting can't overflow the stack.
   - This makes the result independent of input order (§6.1): the copy kept is always the one with the lowest DocId.
   - Documents that can't be placed (missing parent or a cycle) are kept at the end rather than dropped, so the next step fails loudly on them.
3. **Family process (`Family.Build` + `Deduper`): deduplicates whole families, never single documents (§3.5).**
   - **Why (INGEST-4471):** the old tool suppressed any document whose sha256 had already been seen, including attachments that belong to a different family. As a result:
     - DOC-000004 arrived in review without `vendor-report.pdf` (DOC-000005).
     - DOC-000009 arrived without either of its attachments.
   - **`Family.Build`** groups the reordered documents into families. A family is a top-level document and all its descendants.
   - **Family key:**
     - **Email:** the step 1 key plus the attachment tree. Each descendant is identified by the sha256 chain from the root's attachment down to it.
     - **Loose file:** `loose:` + its sha256.
   - **`Deduper`:** the first family with a given key is produced whole; a later family with the same key is suppressed whole.
     - Same email, same attachments (A{X,Z} twice): suppressed.
     - Same email, different attachment set (A{X,Z} and A{X,W}): both are produced in full.
   - **Every row in a family gets:**
     - FamilyID = the root's DocId
     - SentDate = the root email's date in UTC `YYYY-MM-DDTHH:MM:SSZ` (§5)
   - **Sample batch:** DOC-000005 is now kept, and DOC-000009..011 are suppressed as one family, a copy of DOC-000001.

## What I didn't get to

- **Email headers.** The batch schema has no `cc`, `bcc` or `Message-ID`, so the email key only uses `from`, `to`, `subject`, `sentDate`, `body` and the attachments.
  - Two emails that differ only in cc/bcc would be treated as duplicates, and one would be suppressed.
  - With a Message-ID, matching copies would be exact instead of depending on normalisation.
- **Memory at the 2M-document scale (§6.2): not tested.** The whole batch is loaded and grouped in memory, and a batch near 2M documents can be around 2 GB of JSON. I didn't run the tool at that size, so I don't know its memory footprint.
  - **Proposed approach: split the work into chunks.** The constraint is that a chunk must never split a family or separate two copies of the same family. Otherwise §3.5 or §3.4 breaks.
   

## What I'd do next

- **Build a batch program that divides the input into chunks**, following the approach in "What I didn't get to":
  - split by family first, then by family key;
  - dedup each chunk on its own;
  - append each chunk's rows to the load file.

  Then run it on a generated batch of about 2M documents and measure time and peak memory.
- **Test edge cases:**
  - **Load file:** commas, quotes or line breaks in `FileName`.
  - **Dates:** a missing or unparseable `sentDate`; the same moment written with different UTC offsets.
  - **Family structure:** a missing parent, a `parentId` cycle, deep nesting (an email attached to an email attached to an email).
  - **Email matching:**
    - the same email with and without attachments;
    - two emails that differ only in whitespace or case.
  - **Input:** a duplicate `docId`, an unknown `docType`, an empty batch.
  - **Chunking:** a family whose documents end up far apart in the input; two copies of the same family that start in different chunks. The chunked output must be identical to the single-pass output.

## If you reimplemented in another language

Why, and what you did to make sure the output contract is preserved.


## Working with the AI

What it got right, what you had to correct or reject, and anything you'd warn a teammate about.

- **Transcripts:** [transcripts/](transcripts/). `04-family-dedup-and-decisions.md` covers the family process, the comparison of old and new output, and writing this file.

- I asked for a "new family with only the missing files" when the same email appeared with a different attachment set. The AI pointed out that this conflicts with §3.5 and would reintroduce INGEST-4471. It implemented whole-family production instead and flagged the change for me to confirm. I agreed.

