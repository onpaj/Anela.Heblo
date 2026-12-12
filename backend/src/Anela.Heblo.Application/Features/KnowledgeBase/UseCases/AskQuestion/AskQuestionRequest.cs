using System.ComponentModel.DataAnnotations;
using Anela.Heblo.Application.Features.KnowledgeBase.Contracts;
using Anela.Heblo.Application.Shared;
using MediatR;

namespace Anela.Heblo.Application.Features.KnowledgeBase.UseCases.AskQuestion;

public class AskQuestionRequest : IRequest<AskQuestionResponse>
{
    [Required, MinLength(1), MaxLength(2000)]
    public string Question { get; set; } = string.Empty;

    [Range(1, 20)]
    public int TopK { get; set; } = 5;
}

public class AskQuestionResponse : BaseResponse
{
    public Guid? Id { get; set; }
    public string Answer { get; set; } = string.Empty;
    public List<SourceReference> Sources { get; set; } = [];
    public List<UsedRecommendation> Recommendations { get; set; } = [];
}

public class UsedRecommendation
{
    public int Id { get; set; }
    public string ProductFamily { get; set; } = string.Empty;
    public string Excerpt { get; set; } = string.Empty;
    public RecommendationMatchKind MatchedOn { get; set; }
    public string MatchedValue { get; set; } = string.Empty;
}

public class SourceReference
{
    public Guid ChunkId { get; set; }
    public Guid DocumentId { get; set; }
    public string Filename { get; set; } = string.Empty;
    public string Excerpt { get; set; } = string.Empty;
    public double Score { get; set; }
}
