using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using Anela.Heblo.Xcc.Domain;

namespace Anela.Heblo.Domain.Features.ProductRecommendations
{
    public class ProductRecommendation : IEntity<int>
    {
        public const int MaxTextLength = 4000;
        public const int MaxKeywordLength = 50;
        public const int MaxKeywords = 20;
        public const int MaxProductKeyLength = 50;

        public int Id { get; set; }

        public RecommendationKeyType KeyType { get; set; }

        [Required]
        [MaxLength(MaxProductKeyLength)]
        public string ProductKey { get; set; } = null!;

        [Required]
        [MaxLength(MaxTextLength)]
        public string Text { get; set; } = null!;

        public List<string> Keywords { get; set; } = new();

        [Required]
        public DateTime CreatedAt { get; set; }

        [Required]
        [MaxLength(100)]
        public string CreatedByUserId { get; set; } = null!;

        [MaxLength(100)]
        public string? CreatedByUsername { get; set; }

        public DateTime? ModifiedAt { get; set; }

        [MaxLength(100)]
        public string? ModifiedByUserId { get; set; }

        [MaxLength(100)]
        public string? ModifiedByUsername { get; set; }

        public bool IsDeleted { get; set; }
        public DateTime? DeletedAt { get; set; }

        [MaxLength(100)]
        public string? DeletedByUserId { get; set; }

        [MaxLength(100)]
        public string? DeletedByUsername { get; set; }

        public static ProductRecommendation Create(
            RecommendationKeyType keyType, string productKey, string text,
            IEnumerable<string>? keywords, string userId, string? username, DateTime now)
        {
            if (string.IsNullOrWhiteSpace(productKey))
                throw new ArgumentException("Product key cannot be empty", nameof(productKey));

            var normalizedKey = productKey.Trim().ToUpperInvariant();
            if (normalizedKey.Length > MaxProductKeyLength)
                throw new ArgumentException("Product key is too long", nameof(productKey));

            EnsureValid(text, keywords);

            return new ProductRecommendation
            {
                KeyType = keyType,
                ProductKey = normalizedKey,
                Text = text.Trim(),
                Keywords = NormalizeKeywords(keywords),
                CreatedAt = now,
                CreatedByUserId = userId,
                CreatedByUsername = username
            };
        }

        public void Update(string text, IEnumerable<string>? keywords, string userId, string? username, DateTime now)
        {
            EnsureValid(text, keywords);

            Text = text.Trim();
            Keywords = NormalizeKeywords(keywords);
            ModifiedAt = now;
            ModifiedByUserId = userId;
            ModifiedByUsername = username;
        }

        public void SoftDelete(string userId, string? username, DateTime now)
        {
            IsDeleted = true;
            DeletedAt = now;
            DeletedByUserId = userId;
            DeletedByUsername = username;
        }

        public static List<string> NormalizeKeywords(IEnumerable<string>? raw)
        {
            if (raw == null)
                return new List<string>();

            return raw
                .Select(k => k?.Trim() ?? string.Empty)
                .Where(k => k.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static string? ValidateText(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return "text_required";

            return text.Trim().Length > MaxTextLength ? "text_too_long" : null;
        }

        public static string? ValidateKeywords(IEnumerable<string>? raw)
        {
            var keywords = NormalizeKeywords(raw);

            if (keywords.Any(k => k.Length > MaxKeywordLength))
                return "keyword_too_long";

            return keywords.Count > MaxKeywords ? "too_many_keywords" : null;
        }

        private static void EnsureValid(string? text, IEnumerable<string>? keywords)
        {
            var error = ValidateText(text) ?? ValidateKeywords(keywords);
            if (error != null)
                throw new ArgumentException(error);
        }
    }
}
