namespace Anela.Heblo.Application.Features.KnowledgeBase.Services;

public interface IConversationRelevanceFilter
{
    /// <summary>
    /// Returns false only when the model clearly answers "NE"; any other answer counts as advice.
    /// Exceptions from the model client propagate.
    /// </summary>
    Task<bool> IsAdviceAsync(string transcript, CancellationToken ct = default);
}
