# Product recommendations in knowledge-base answers — design

Date: 2026-12-12
Status: awaiting approval
Builds on: `docs/superpowers/specs/2026-12-11-product-recommendations-design.md` (#4702)
Process docs touched: `flow-knowledge-base-ask`, `module-product-recommendations`

## Intent

Customer care writes lasting facts about product families in the catalog tab **Doporučení**
("this line suits atopic skin", "not for pregnancy"). Today nothing reads them. When staff ask the
knowledge base (`/knowledge-base`, MCP `AskKnowledgeBase`) something like "co doporučit na
atopickou pokožku?", the answer should use those recommendations, not only old chats and documents.

The owner chose a **shared vocabulary**: the recommendation keywords and the KB question problem
tags become one vocabulary, so matching is exact and explainable ("matched on tag *atopická
pokožka*"). Customer care must still be able to coin new keywords freely.

## Goals

- A recommendation whose keyword equals one of the question's problem tags is put into the answer prompt.
- A recommendation for a product family the question names is put into the answer prompt.
- The Doporučení keyword field suggests existing KB problem tags, so customer care reuses wording.
- Recommendation keywords join the tag library the query-expansion model sees, so a question about
  "atopie" is tagged with the keyword customer care already uses.
- Staff can see which recommendations an answer used.

## Non-goals

- Vector search over recommendation texts (option C). Revisit if logs show tagging misses.
- Smartsupp draft replies and the article writer. Their expansion prompts are plain text and produce
  no tags, so tag matching cannot work there without changing those prompts. A later phase.
- Managing the vocabulary (merge, rename, delete tags). Tags stay free text.
- Backfilling tags on old questions.

## Anti-goals

- A recommendation must never silently override the documents. It is extra context, labelled as
  customer-care knowledge; the model still answers in the existing advisor style.
- Recommendations must not break or slow the answer when the recommendations table is unavailable:
  a lookup failure logs and continues without them.
- No restriction on what customer care can type as a keyword (that was option A, rejected).

## Approaches considered

| | Approach | Trade-off |
|---|---|---|
| A | Keywords pickable only from the existing tag list | Exact matches, but a problem nobody has asked about yet can't be labelled. Rejected: customer care must add new vocabulary. |
| **B** | **Shared vocabulary both ways + exact tag match + named-product family match** | **Chosen.** No new infrastructure, explainable, uses the tags we already extract. Misses when the model tags a question differently. |
| C | B + embeddings of recommendation texts | Catches tagging misses, but needs a vector column, embedding on every save/edit, a threshold to tune. Deferred until logs show B misses too much. |

## Design

### 1. Shared vocabulary

**Library for the expansion model** (`QuestionTagLibrary`): the `Problémy:` line becomes the union of
- all distinct active recommendation keywords (lowercased) — always included, not subject to the
  200-tag cap, listed first, and
- the existing top-200 KB problem tags by frequency, minus duplicates.

The expansion prompt already tells the model to reuse an existing tag verbatim when it fits, so no
prompt change is needed. The 10-minute cache stays; a new keyword reaches the model within 10 minutes.

**Keyword suggestions** (`GET api/product-recommendations/keywords?search=`): returns the union of
existing recommendation keywords and KB problem tags matching `search` (substring, case-insensitive),
deduplicated case-insensitively, recommendation keywords first, same limit (20). The tab UI is
unchanged — it already autocompletes from this endpoint.

Because KB tags are lowercase nominative singular, the Doporučení keyword input should hint at the
same form (placeholder text, e.g. "např. atopická pokožka"). Stored keywords keep their typed casing
(existing behaviour); all matching is case-insensitive.

### 2. Matching at answer time

New application service in the ProductRecommendations module, exposed to KnowledgeBase through a
contract (module boundary, same pattern as `ISmartsuppKnowledgeSource`):

```
IRecommendationKnowledgeSource.FindAsync(problemTags, productTags, ct)
  -> IReadOnlyList<MatchedRecommendation>
     { Id, ProductFamily, FamilyProductNames[], Text, Keywords[], MatchedOn: Tag|Product, MatchedValue }
```

- **Tag match**: active recommendations where any keyword equals (case-insensitive) any problem tag.
  New repository method using the existing GIN index on `Keywords` (compare lowercased).
- **Product match**: each product tag is a product *name* as the customer wrote it (not a code).
  Resolve it against the catalog product list already cached for the KB (`ProductEnrichmentCache`,
  Product + Goods): case- and diacritics-insensitive substring match of the tag in the product name
  (or name in tag). Take the families (`code[..6]`) of the hits; load their active recommendations.
  A tag matching more than 5 families is treated as too generic and ignored.
- De-duplicate by recommendation id; cap at **10** recommendations, product matches first, then
  tag matches newest-first.

### 3. Prompt

`AskQuestionHandler` gets the tags from the search step (they are already on the scoped
`IRagInteractionRecorder`; expose them, or return them on `SearchDocumentsResponse`), calls the
knowledge source, and fills a new `{recommendations}` placeholder in `AskQuestionSystemPrompt`.
Each entry is rendered as:

```
Řada <FAMILY> (<product names, comma-separated>) — klíčová slova: <keywords>
<text>
```

The default prompt gains a short section: these are verified recommendations from Anela customer
care; prefer them when relevant; link the products with their codes as usual. An overridden prompt
without `{recommendations}` gets the same section **appended** to its end (never dropped), so a
Key Vault override can't silently disable the feature. *(Builder-check call: App Settings on
`heblo`/`heblo-test` carry no `KnowledgeBase` override; Key Vault could not be checked, hence the
append fallback.)*

**No-chunks path**: today the handler returns the fixed "nenašla jsem" answer when no chunk passes
the threshold. It now does so only when there are **no chunks and no recommendations**; with
recommendations alone it calls the model.

### 4. Logging and visibility

- New `RagInteractionLogs` column `int[] RecommendationIds` with the ids injected — migration
  required. Lets us measure hit rate and find misses. *(Call: v1 stores them only; the feedback page
  and tag stats don't show them. Reviewers already see the full rendered system prompt in the log,
  which contains the recommendations.)*
- `AskQuestionResponse` gains `Recommendations[]` `{ id, productFamily, text (first 200 chars), matchedOn, matchedValue }`.
  The KB answer UI lists them under the sources as "Doporučení: <family> — shoda na <value>".
  MCP `AskKnowledgeBase` returns them too.

### 5. Docs

Update `flow-knowledge-base-ask` (data flow steps, config, quirks), `module-product-recommendations`
(now has a consumer; `owns` gains the knowledge-source file), `docs/features/product-recommendations.md`
("Next phase" → done). Run `python3 scripts/process-docs/check.py index`.

### 6. Permissions (owner decision)

- Anyone with KB access (`Customer_KnowledgeBase` read, page or MCP) gets answers that use and list
  recommendations; **no** extra `customer.product_recommendations.read` check.
- The keyword suggestion endpoint may return KB problem tags to anyone with
  `customer.product_recommendations.read`; no extra gate.

## Constraints

- Module boundaries: KnowledgeBase may not reference ProductRecommendations persistence directly;
  go through a contract interface.
- DTOs are classes, not records.
- New ErrorCodes are not expected; if one is added, update the `ErrorHandlingTests` range and `i18n.ts`.
- InMemory tests can't exercise array GIN queries faithfully; the tag-match repository query needs a
  test against real Postgres (Integration category) or a translation EF handles on both.

## Left to the builder

- Whether tags reach the handler via the recorder or the search response.
- Exact repository query shape for case-insensitive array overlap.
- Exact Czech wording of the prompt section and UI labels.
- Diacritics folding helper (reuse one if it exists in the codebase).
