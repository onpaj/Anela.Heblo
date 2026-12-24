---
process: flow-knowledge-base-ask
kind: workflow
module: knowledge-base
summary: Answers a staff question from the knowledge base — expands the query with Claude, finds the closest chunks by vector similarity, lets Claude write a Czech answer with product links resolved from the catalog, tags the question with problem and product tags, injects matching customer-care recommendations (Doporučení) into the prompt, logs the interaction to RagInteractionLogs and collects 1–5 star feedback.
owns:
  - backend/src/Anela.Heblo.Application/Features/KnowledgeBase/UseCases/AskQuestion/**
  - backend/src/Anela.Heblo.Application/Features/KnowledgeBase/UseCases/SearchDocuments/**
  - backend/src/Anela.Heblo.Application/Features/KnowledgeBase/UseCases/SubmitFeedback/**
  - backend/src/Anela.Heblo.Application/Features/KnowledgeBase/UseCases/GetFeedbackList/**
  - backend/src/Anela.Heblo.Application/Features/KnowledgeBase/UseCases/GetQuestionTagStats/**
  - backend/src/Anela.Heblo.Application/Features/KnowledgeBase/Pipeline/**
  - backend/src/Anela.Heblo.Application/Features/KnowledgeBase/KnowledgeBaseConstants.cs
  - backend/src/Anela.Heblo.Application/Features/KnowledgeBase/Contracts/IRecommendationKnowledgeSource.cs
  - backend/src/Anela.Heblo.Application/Features/KnowledgeBase/Services/ProductFamilyMatcher.cs
  - backend/src/Anela.Heblo.Application/Features/KnowledgeBase/Services/RecommendationPromptFormatter.cs
  - backend/src/Anela.Heblo.Application/Shared/Rag/RagQueryExpander.cs
  - backend/src/Anela.Heblo.Application/Shared/Rag/RagExpansion*.cs
  - backend/src/Anela.Heblo.Application/Shared/Rag/RagInteractionRecorder.cs
  - backend/src/Anela.Heblo.Application/Shared/Rag/RagInteractionLogFactory.cs
  - backend/src/Anela.Heblo.Application/Shared/Rag/RagFeedback*.cs
  - backend/src/Anela.Heblo.Domain/Features/Rag/**
  - backend/src/Anela.Heblo.Persistence/Rag/**
  - backend/src/Anela.Heblo.API/MCP/Tools/KnowledgeBaseTools.cs
verified_at: "0f56d8740"
related: [job-knowledge-base-ingestion, flow-article-generation]
---

# Knowledge base question & answer

## Purpose
Lets customer-care staff ask "what do we usually recommend for…?" and get an answer grounded in
Anela's own documents and past customer conversations, instead of searching them by hand. The
answer is in Czech, written as an Anela skin-care advisor, cites its sources, and turns every
mentioned Anela product into a link to the e-shop. Staff rate each answer (precision and style,
1–5) so the prompts can be tuned; a reviewer browses those ratings on `/knowledge-base/feedback`.
Every question is also tagged with the skin problems and products it mentions, so the feedback
page can answer "most frequent questions in a period / about a product / about a problem"
(tab Poradenství (KB): date range, problem and product filters, and a tag frequency panel).

Where it is used:
- Page `/knowledge-base` ("Poradenství (KB)"), tab **Hledat** — it calls *Ask*, not plain search.
  Each answer shows its sources (click → chunk detail) and a feedback form.
- MCP tools **`AskKnowledgeBase`** (answer) and **`SearchKnowledgeBase`** (raw chunks), both
  gated by `Customer_KnowledgeBase` read.
- The *search* half (steps 1–4) is reused through module contracts by the Smartsupp draft reply
  and the AI article writer (`ISmartsuppKnowledgeSource`, `IArticleKnowledgeSource`).

## Trigger
On demand, no schedule:
- `POST /api/KnowledgeBase/ask` `{question, topK}` and `POST /api/KnowledgeBase/search`
  `{query, topK}` — `Customer_KnowledgeBase` read. `question`/`query` 1–2000 chars, `topK` 1–20
  (default 5; the page sends no `topK`).
- `POST /api/KnowledgeBase/feedback` `{logId, precisionScore, styleScore, comment}` — read.
- `GET /api/KnowledgeBase/feedback/list` — **write** permission.
- `GET /api/KnowledgeBase/feedback/tag-stats?dateFrom=&dateTo=` — **write** permission; tag
  frequencies for the frequency panel. The page calls it only for users with KB permission.

## Data flow
1. **Query expansion** (`RagQueryExpander`): Claude `QueryExpansionModel`
   (`claude-haiku-5-5`) rewrites the question into the same Czech key/value shape the
   chunk summaries use (Problém / Kontext / Doporučení / Ingredience), prompt
   `KnowledgeBase:QueryExpansionPrompt`. Network/timeout errors or an empty reply → raw question.
   The KB prompt asks for JSON `{expanded, problemTags, productTags}`: Czech, lowercase,
   free-text tags; product tags are product *names* as the customer wrote them, not catalog
   codes. Its `{EXISTING_TAGS}` placeholder is filled by `QuestionTagLibrary` with the 200 most
   frequent existing tags per kind (KB rows only, cached 10 min), so the model reuses wording —
   the vocabulary starts empty and builds itself. The `Problémy:` line also lists the
   recommendation keywords (`IRecommendationKnowledgeSource.GetVocabularyAsync`, lowercased,
   up to 1000, cached 10 min) first and outside the 200 cap; a KB tag spelled like a keyword is
   listed once. If loading the keywords fails it is logged and only KB tags are used. `RagExpansionParser` strips a ```json fence,
   tolerates raw newlines inside strings, normalises tags (trim, lowercase, collapse spaces),
   dedupes, keeps at most 5 per kind and drops tags over 60 chars. A non-JSON reply → the whole
   reply is embedded with no tags (tags can be lost, the answer never is). Smartsupp, Article
   and Leaflet use plain-text prompts, so their tags are always empty.
2. **Embed** the expanded text with OpenAI `text-embedding-3-large`, 1536 dims. A transient
   network/timeout error returns an empty result (→ "nothing found" answer), not an error. An
   OpenAI `ClientResultException` with status 429 (e.g. `insufficient_quota`) or 5xx returns
   `Success = false` with `KnowledgeBaseAiUnavailable` (2004); `Ask` passes it on without
   calling the chat model. No retry is added.
3. **Vector search** (`KnowledgeBaseRepository.SearchSimilarAsync`, raw SQL, 120 s timeout):
   top `topK` rows of `public."KnowledgeBaseChunks"` joined to `KnowledgeBaseDocuments`, ordered
   by cosine distance `"Embedding" <=> @embedding`; `Score = 1 − distance`. All chunks are
   searched — no filter by document type or status.
4. **Threshold**: drop chunks with `Score < MinSimilarityScore` (0.55). The kept chunks, the
   expanded query and `topK` are stored in the scoped `RagInteractionRecorder`.
   `/search` and MCP `SearchKnowledgeBase` stop here and return the chunks plus
   `BelowThresholdCount`.
5. **Recommendations lookup** (`AskQuestionHandler.FindRecommendationsAsync`), after search, from
   the question's tags held by the recorder: product tags → product families
   (`ProductFamilyMatcher`), then `IRecommendationKnowledgeSource.FindAsync(problemTags, families,
   limit 10)`. The matcher normalises tags for search (diacritics/case), skips tags under 3
   characters, and matches a tag to catalog products (`ProductEnrichmentCache`) whose name
   contains the tag or is contained in it; a tag matching more than 5 families (`MaxFamiliesPerTag`)
   is ignored as too generic. A family is the first 6 characters of the product code, upper-cased.
   The source returns active (non-deleted) recommendations of those families first (match kind
   Product), then those having any keyword equal (case-insensitive) to a problem tag (match kind
   Tag), each newest first, deduplicated by id and cut to `MaxRecommendationsPerAnswer` (10). Any
   exception (not cancellation) is logged and the answer proceeds without recommendations.
6. **No chunk and no recommendation left** → fixed answer "V dostupných dokumentech jsem nenašla relevantní informaci
   k vaší otázce.", no LLM call, no sources. With zero chunks
   but at least one recommendation the answer is still generated, from the recommendations alone.
7. **Prompt**: chunk `Content`s joined with `---`, Markdown links stripped to their text
   (`ContextSanitizer`, so old `[name](url)` links in chats don't teach the model stale URLs).
   Product table = every catalog product of type Product or Goods as `CODE | Name`, sorted by
   code, from `ProductEnrichmentCache`. Recommendations are rendered by
   `RecommendationPromptFormatter` into the `{recommendations}` section of the prompt: per item
   `Řada <FAMILY> (<product names of the family>) — klíčová slova: …` plus the text, items
   separated by a blank line, or `(žádná)` when none. If a custom `AskQuestionSystemPrompt` lacks
   `{recommendations}`, the intro text (`RecommendationsIntro`, the same one the default prompt uses)
   plus the section are appended to the end of the prompt, and nothing is appended when there are
   no recommendations; a warning is logged once per process. The recommendations section is
   substituted last, so `{context}`/`{products}`/`{query}` tokens inside recommendation text are
   not expanded. Product names in an entry are de-duplicated. The default prompt tells the model to prefer these vetted tips over general
   context. `AskQuestionSystemPrompt` gets `{context}`,
   `{products}`, `{query}` substituted; sent as system message + the question as user message.
8. **Answer** by the KB-keyed chat client (`knowledge-base-answer`) = default Anthropic client
   (`KnowledgeBase:ChatModel` `claude-sonnet-5-5`, max 4096 tokens) wrapped in
   `PostAnswerEnrichmentMiddleware`.
9. **Product links** (middleware): `[Name](CODE)` → `[Name](product URL)`, or just `Name` when the
   product has no URL or the code is unknown. A bare `(CODE)` of a known product →
   `[catalog name](URL)` or the catalog name; unknown bare tokens are left alone. The known
   codes it resolved (distinct, in order of first appearance in the raw answer) are published
   on `ChatResponse.AdditionalProperties["anela.recommendedProductCodes"]`.
10. **Log** (`QuestionLoggingBehavior`, KB-only MediatR behavior): one `public."RagInteractionLogs"`
   row with `Feature = 0` (KnowledgeBase): user id, question, expanded query, `TopK`,
   `SourceCount`, `RetrievedChunksJson` (jsonb, full chunk text + scores), rendered system
   prompt, answer, `DurationMs`, plus `ProblemTags`, `ProductTags` and
   `RecommendedProductCodes` (`text[]`) and `RecommendationIds` (ids of the recommendations injected;
   `integer[]`, default `{}`, migration `AddRagInteractionLogRecommendationIds`); GIN indexes on the two tag columns. Its id is returned as `id`; the page shows the feedback form
   only when an id came back. Log write failures are logged and swallowed.
11. **Response**: `answer` + `sources[]` (chunk id, document id, filename, first 200 characters,
    score) + `recommendations[]` (`UsedRecommendation`: id, product family, first 200 characters
    of the text, `matchedOn` Product/Tag, `matchedValue` = family code or the matching tag). The
    page shows them in an open-by-default "Doporučení (n)" accordion under the sources.
12. **Feedback**: `SubmitFeedbackHandler` sets `PrecisionScore`, `StyleScore` (each 1–5) and
    `FeedbackComment` on the log row.

## Logic & formulas
- Similarity: cosine similarity on the HNSW index `idx_kb_chunks_embedding`
  (`vector_cosine_ops`); chunks were embedded from their **summary**, the answer context uses
  their **content** (see `job-knowledge-base-ingestion`).
- `MinSimilarityScore` 0.55 is applied after `LIMIT topK`, so the answer uses at most `topK`
  chunks and often fewer.
- Product cache: in-memory singleton, reloaded at most once per
  `ProductEnrichmentCacheTtlMinutes` (60) on first use after expiry, from
  `IProductCatalogQueryService.GetActiveProductsAsync` (catalog `ProductType.Product` or
  `Goods`; `Url` = the catalog's e-shop URL).
- Feedback rules: the log must exist and be `Feature = KnowledgeBase` (else 404
  `KnowledgeBaseFeedbackLogNotFound`), belong to the current user (else `Forbidden`), and have no
  score yet (else 409 `KnowledgeBaseFeedbackAlreadySubmitted`). One rating per answer, by its
  asker only.
- Feedback list: KnowledgeBase rows only, filters `hasFeedback`, `userId`, `dateFrom`/`dateTo`
  (`yyyy-MM-dd`, inclusive Europe/Prague calendar days → `CreatedAt >=` start of `dateFrom` and
  `<` start of the day after `dateTo`; `9999-12-31` = no upper bound), `problemTag`, `productTag`
  (exact match on the normalised tag; an over-long value is kept, so it matches nothing instead
  of silently dropping the filter); sort `CreatedAt`
  (default, desc), `PrecisionScore`, `StyleScore`; page size 10/20/50 (else 20); stats = total
  questions, total rated, average precision and style.
- Tag stats: count of rows per tag for each kind (Problem, Product, RecommendedProduct) in the
  Prague-day range, grouped in memory over the three projected arrays.
- Errors: Claude network/timeout/cancel/disposed → `Success = false`,
  `KnowledgeBaseAiUnavailable` (503); such answers are not logged. The same code (2004) is
  returned when the OpenAI embedding call answers 429 or 5xx. Other OpenAI 4xx (e.g. 401/403 from
  a bad API key) are configuration errors and still surface as 500.

## Configuration
| Key | Repo default | Meaning |
|---|---|---|
| `KnowledgeBase:QueryExpansionEnabled` | true | Rewrite the question before embedding |
| `KnowledgeBase:QueryExpansionModel` | `claude-haiku-5-5` | Model for the rewrite |
| `KnowledgeBase:QueryExpansionPrompt` | Czech prompt in `KnowledgeBaseOptions` | Rewrite + tagging instructions; an override must keep the JSON shape and `{EXISTING_TAGS}`, or tagging silently stops (no KV/App Setting override in prod as of 2026-10-14) |
| `KnowledgeBase:MinSimilarityScore` | 0.55 | Chunk cut-off |
| `KnowledgeBase:AskQuestionSystemPrompt` | Czech advisor prompt in `KnowledgeBaseOptions` | Answer prompt with `{context}`, `{products}`, `{query}` and `{recommendations}` (missing → appended) |
| `KnowledgeBase:ChatModel` / `ChatMaxTokens` | `claude-sonnet-5-5` / 4096 | Answer model (app-wide default client); `ChatMaxTokens` is passed explicitly as the answer's output cap and is also the adapter-wide fallback `max_tokens` for callers that pass none |
| `KnowledgeBase:EmbeddingModel` / `EmbeddingDimensions` | `text-embedding-3-large` / 1536 | Query embedding; must match ingestion |
| `KnowledgeBase:ProductEnrichmentCacheTtlMinutes` | 60 | Product link cache lifetime |
| `KnowledgeBase:MaxRetrievedChunks` | 5 | **Not read anywhere**; `topK` comes from the request |
| `Anthropic:HttpTimeoutSeconds` | 180 | HTTP timeout of the Claude client |

## Runtime facts
- **2026-11-23: answers were cut off mid-sentence in prod** (v3.170.0) at the old 1024-token cap —
  a Czech answer with several product links exceeds it, and the cut landed inside an unfinished
  `[Name](CODE)` link, which then rendered as raw `[Name…`. The cap is now 4096 and a truncated
  answer (`stop_reason = max_tokens`) logs a warning "KnowledgeBase/Ask answer truncated…".

## Known quirks
- **Questions asked before the tagging deploy (2026-10) have no tags** — a backfill job is
  planned, not built. Filters and the frequency panel cover only newer questions until then.
- **The stats bar ignores the date and tag filters**: it always counts all KB questions, so it
  won't match a filtered table.
- **New tags reach the library with up to 10 min delay** (cache), so two similar questions
  in quick succession can coin near-duplicate tags.
- **Tag recall is imperfect**: in a live probe a stye ("ječné zrno") got no problem tag and a
  product tag appeared in one run but not the next. Operational questions (ordering, stock)
  correctly get no problem tag. Tags can't be merged or renamed yet.
- **Answers can repeat the same conversation several times.** Every topic chunk of a
  conversation carries the whole transcript as content; when several topics of one conversation
  match, the full transcript lands in the prompt once per topic and is listed as several sources.
- **Recommendation matching depends on tags**: no tags (non-JSON expansion reply, `QueryExpansionEnabled`
  off) → no recommendations. Tag-to-keyword match is exact (case-insensitive); product matching is
  by substring of the catalog name, so a generic product tag matching over 5 families is dropped.
- **Recommendation keywords in the tag vocabulary are up to 10 min stale** (cached with the tag
  library), so a freshly added keyword reaches the tagger after the cache expires.
- **Smartsupp and Article do not use recommendations** — only Ask injects them; both only reuse the search half.
- **Failed and half-indexed documents are searched too** — the search has no `Status` filter
  (see the failed-file quirk in `job-knowledge-base-ingestion`).
- **Gift sets never get links**: the product table and link resolver use only catalog types
  Product and Goods, so a `BAL…`/`SET…` code the model emits is shown as plain name.
- **Product links can be up to 60 min stale** after a catalog URL change (singleton cache).
- **The "no relevant information" answer is logged and rateable** like a real answer; a failed
  Claude call is not logged at all, so the feedback stats only cover answers that came back.
- **MCP calls bypass the request validation**: `topK` and question length limits are
  DataAnnotations checked by MVC only, so MCP `AskKnowledgeBase`/`SearchKnowledgeBase` accept any
  `topK`.
- **`/search` and Smartsupp/Article searches are not logged** by this flow; Smartsupp writes its
  own `RagInteractionLogs` rows with `Feature = 1` (SmartsuppDraftReply) in the same table.
- **The legacy table `KnowledgeBaseQuestionLogs` no longer exists**: migration
  `20260708105245_AddRagInteractionLogs` copied its rows (with feedback) into
  `RagInteractionLogs` — without chunks, expanded query or prompt — and dropped it.
- **The feedback page route is not permission-guarded in the frontend**; the API behind it
  requires write, so read-only users see an empty/error page.
- The page uses `KnowledgeBaseSearchAskTab`; the unused `KnowledgeBaseAskTab.tsx` and
  `KnowledgeBaseSearchTab.tsx` were removed.

## Code entry points
- `backend/src/Anela.Heblo.Application/Features/KnowledgeBase/UseCases/AskQuestion/AskQuestionHandler.cs` — prompt assembly, answer, error handling
- `backend/src/Anela.Heblo.Application/Features/KnowledgeBase/UseCases/SearchDocuments/SearchDocumentsHandler.cs` — expansion, embedding, threshold
- `backend/src/Anela.Heblo.Persistence/KnowledgeBase/KnowledgeBaseRepository.cs` — `SearchSimilarAsync` SQL
- `backend/src/Anela.Heblo.Application/Features/KnowledgeBase/Pipeline/PostAnswerEnrichmentMiddleware.cs` — product link rewriting
- `backend/src/Anela.Heblo.Application/Features/KnowledgeBase/Pipeline/ProductEnrichmentCache.cs` — product table source + TTL
- `backend/src/Anela.Heblo.Application/Features/KnowledgeBase/Pipeline/QuestionLoggingBehavior.cs` — RagInteractionLogs write
- `backend/src/Anela.Heblo.Application/Shared/Rag/RagInteractionRecorder.cs` — scoped capture shared with Smartsupp
- `backend/src/Anela.Heblo.Application/Features/KnowledgeBase/UseCases/SubmitFeedback/SubmitFeedbackHandler.cs` — rating rules
- `backend/src/Anela.Heblo.Persistence/Rag/RagInteractionLogRepository.cs` — feedback list, filters, stats, tag counts
- `backend/src/Anela.Heblo.Application/Shared/Rag/RagExpansionParser.cs` — expansion JSON → embed text + tags
- `backend/src/Anela.Heblo.Application/Features/KnowledgeBase/Services/QuestionTagLibrary.cs` — `{EXISTING_TAGS}` library (KB tags + recommendation keywords); also `IProblemTagVocabulary` for the product-recommendations module
- `backend/src/Anela.Heblo.Application/Features/KnowledgeBase/Services/ProductFamilyMatcher.cs` — product tags → families
- `backend/src/Anela.Heblo.Application/Features/KnowledgeBase/Services/RecommendationPromptFormatter.cs` — prompt section + fallback append
- `backend/src/Anela.Heblo.Application/Features/KnowledgeBase/Contracts/IRecommendationKnowledgeSource.cs` — KB-owned contract, implemented by product-recommendations
- `backend/src/Anela.Heblo.Application/Features/KnowledgeBase/UseCases/GetQuestionTagStats/GetQuestionTagStatsHandler.cs` — tag-stats endpoint
- `frontend/src/components/feedback/KbTagFrequencyPanel.tsx` — frequency panel on the feedback page
- `backend/src/Anela.Heblo.API/MCP/Tools/KnowledgeBaseTools.cs` — MCP tools
- `frontend/src/components/knowledge-base/KnowledgeBaseSearchAskTab.tsx` — the page's ask UI
