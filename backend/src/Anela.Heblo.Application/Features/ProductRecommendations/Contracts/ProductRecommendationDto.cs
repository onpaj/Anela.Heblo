namespace Anela.Heblo.Application.Features.ProductRecommendations.Contracts
{
    public class ProductRecommendationDto
    {
        public int Id { get; set; }
        public string ProductKey { get; set; } = null!;
        public string Text { get; set; } = null!;
        public List<string> Keywords { get; set; } = new();
        public DateTime CreatedAt { get; set; }
        public string? CreatedByUsername { get; set; }
        public DateTime? ModifiedAt { get; set; }
        public string? ModifiedByUsername { get; set; }
    }
}
