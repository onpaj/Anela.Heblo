# KnowledgeBase: map OpenAI ClientResultException (429/5xx) to KnowledgeBaseAiUnavailable

Issue: onpaj/Anela.Heblo#4493

## Goal
`POST /api/KnowledgeBase/Ask` must not return a bare 500 when OpenAI answers 429 (insufficient_quota) or 5xx.

## Steps
1. Tests first: embedding 429/500/503 in `SearchDocumentsHandler` -> `Success=false`, `KnowledgeBaseAiUnavailable`; chat 429/503 in `AskQuestionHandler` -> same; search failure propagated by Ask without calling chat.
2. `SearchDocumentsHandler`: catch `ClientResultException` with status 429 or >=500 around the embedding call.
3. `AskQuestionHandler`: propagate the search error; catch the same exception around chat completion.
4. Add `System.ClientModel` reference to the Application project (version matches the one already resolved via the OpenAI adapter).
5. No retries added (retrying insufficient_quota cannot help). OpenAI billing is out of scope.
