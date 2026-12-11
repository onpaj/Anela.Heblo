using Anela.Heblo.Domain.Features.KnowledgeBase;
using Anela.Heblo.Persistence;
using Anela.Heblo.Persistence.KnowledgeBase;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Anela.Heblo.Tests.KnowledgeBase;

public class KnowledgeBaseRepositorySourcePrefixTests
{
    private static KnowledgeBaseDocument Doc(string sourcePath, DocumentStatus status) => new()
    {
        Id = Guid.NewGuid(),
        Filename = "f.txt",
        SourcePath = sourcePath,
        ContentType = "text/plain",
        ContentHash = Guid.NewGuid().ToString("N"),
        Status = status,
        CreatedAt = new DateTime(2026, 11, 2, 10, 0, 0, DateTimeKind.Utc)
    };

    [Fact]
    public async Task GetDocumentRefsBySourcePathPrefixAsync_ReturnsOnlyMatchingPrefix()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase($"KbPrefix_{Guid.NewGuid()}")
            .Options;
        await using var context = new ApplicationDbContext(options);
        var match1 = Doc("smartsupp/c-1", DocumentStatus.Indexed);
        var match2 = Doc("smartsupp/c-2", DocumentStatus.Skipped);
        context.KnowledgeBaseDocuments.AddRange(match1, match2, Doc("https://sharepoint/x.pdf", DocumentStatus.Indexed));
        await context.SaveChangesAsync();
        var repository = new KnowledgeBaseRepository(context);

        var refs = await repository.GetDocumentRefsBySourcePathPrefixAsync("smartsupp/");

        Assert.Equal(2, refs.Count);
        Assert.Contains(refs, r => r.Id == match1.Id && r.SourcePath == "smartsupp/c-1" && r.Status == DocumentStatus.Indexed && r.CreatedAt == match1.CreatedAt);
        Assert.Contains(refs, r => r.Id == match2.Id && r.Status == DocumentStatus.Skipped);
    }
}
