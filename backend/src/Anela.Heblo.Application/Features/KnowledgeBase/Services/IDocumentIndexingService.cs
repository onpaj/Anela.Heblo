using Anela.Heblo.Domain.Features.KnowledgeBase;

namespace Anela.Heblo.Application.Features.KnowledgeBase.Services;

public interface IDocumentIndexingService
{
    /// <summary>
    /// Extracts text from <paramref name="content"/>, chunks it, generates embeddings,
    /// persists the chunks, and marks <paramref name="document"/> as Indexed.
    /// When <paramref name="applyRelevanceFilter"/> is set and the content is not advice, the document is marked Skipped and nothing is chunked.
    /// Does NOT call SaveChanges — caller is responsible.
    /// Throws <see cref="NotSupportedException"/> if no extractor handles <paramref name="contentType"/>.
    /// </summary>
    Task IndexChunksAsync(
        byte[] content,
        string contentType,
        KnowledgeBaseDocument document,
        bool applyRelevanceFilter = false,
        CancellationToken ct = default);
}
