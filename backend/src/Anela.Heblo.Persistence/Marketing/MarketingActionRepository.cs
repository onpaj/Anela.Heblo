using Anela.Heblo.Domain.Features.Marketing;
using Anela.Heblo.Persistence.Repositories;
using Anela.Heblo.Xcc.Persistance;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Anela.Heblo.Persistence.Marketing
{
    public class MarketingActionRepository : BaseRepository<MarketingAction, int>, IMarketingActionRepository
    {
        private readonly ILogger<MarketingActionRepository> _logger;

        public MarketingActionRepository(ApplicationDbContext context, ILogger<MarketingActionRepository> logger)
            : base(context)
        {
            _logger = logger;
        }

        public override async Task<MarketingAction?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
        {
            return await Context.Set<MarketingAction>()
                .Include(x => x.ProductAssociations)
                .Include(x => x.FolderLinks)
                .FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, cancellationToken);
        }

        public async Task<PagedResult<MarketingAction>> GetPagedAsync(
            int page = 1,
            int pageSize = 20,
            string? searchTerm = null,
            MarketingActionType? actionType = null,
            DateTime? startDateFrom = null,
            DateTime? startDateTo = null,
            DateTime? endDateFrom = null,
            DateTime? endDateTo = null,
            string? productCodePrefix = null,
            bool includeDeleted = false,
            CancellationToken cancellationToken = default)
        {
            var query = Context.Set<MarketingAction>()
                .Include(x => x.ProductAssociations)
                .Include(x => x.FolderLinks)
                .AsQueryable();

            if (includeDeleted)
            {
                query = query.IgnoreQueryFilters();
            }
            else
            {
                query = query.Where(x => !x.IsDeleted);
            }

            // Text search
            if (!string.IsNullOrWhiteSpace(searchTerm))
            {
                var term = searchTerm.Trim().ToLower();
                query = query.Where(x =>
                    x.Title.ToLower().Contains(term) ||
                    (x.Description != null && x.Description.ToLower().Contains(term)));
            }

            // Action type filter
            if (actionType.HasValue)
            {
                query = query.Where(x => x.ActionType == actionType.Value);
            }

            // Date range filters
            if (startDateFrom.HasValue)
            {
                query = query.Where(x => x.StartDate >= startDateFrom.Value);
            }

            if (startDateTo.HasValue)
            {
                query = query.Where(x => x.StartDate <= startDateTo.Value);
            }

            if (endDateFrom.HasValue)
            {
                query = query.Where(x => x.EndDate.HasValue && x.EndDate >= endDateFrom.Value);
            }

            if (endDateTo.HasValue)
            {
                query = query.Where(x => x.EndDate.HasValue && x.EndDate <= endDateTo.Value);
            }

            // Product code prefix filter
            if (!string.IsNullOrWhiteSpace(productCodePrefix))
            {
                var prefix = productCodePrefix.Trim();
                query = query.Where(x => x.ProductAssociations
                    .Any(pa => prefix.StartsWith(pa.ProductCodePrefix)));
            }

            // Default sort: newest first by StartDate
            query = query.OrderByDescending(x => x.StartDate)
                .ThenByDescending(x => x.CreatedAt);

            var totalCount = await query.CountAsync(cancellationToken);

            var items = await query
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(cancellationToken);

            return new PagedResult<MarketingAction>
            {
                Items = items,
                TotalCount = totalCount,
                PageNumber = page,
                PageSize = pageSize
            };
        }

        public async Task<List<MarketingAction>> GetForCalendarAsync(
            DateTime from,
            DateTime to,
            CancellationToken cancellationToken = default)
        {
            return await Context.Set<MarketingAction>()
                .Include(x => x.ProductAssociations)
                .Include(x => x.FolderLinks)
                .Where(x => !x.IsDeleted &&
                    x.StartDate <= to &&
                    (!x.EndDate.HasValue || x.EndDate >= from))
                .OrderBy(x => x.StartDate)
                .ToListAsync(cancellationToken);
        }

        public async Task<List<MarketingAction>> GetByOutlookEventIdsAsync(
            IReadOnlyCollection<string> outlookEventIds,
            CancellationToken cancellationToken = default)
        {
            if (outlookEventIds.Count == 0)
                return new List<MarketingAction>();

            return await Context.Set<MarketingAction>()
                // Include soft-deleted records — a deleted import must not be re-created.
                .IgnoreQueryFilters()
                .Where(x => x.OutlookEventId != null && outlookEventIds.Contains(x.OutlookEventId))
                .ToListAsync(cancellationToken);
        }

        public void DetachRange(IEnumerable<MarketingAction> actions)
        {
            foreach (var action in actions)
            {
                var entry = Context.Entry(action);
                if (entry.State != EntityState.Detached)
                {
                    entry.State = EntityState.Detached;
                }
            }
        }

        public async Task<List<MarketingAction>> GetSyncedInWindowAsync(
            DateTime fromUtc,
            DateTime toUtc,
            CancellationToken cancellationToken = default)
        {
            return await Context.Set<MarketingAction>()
                .Where(x => !x.IsDeleted &&
                    x.OutlookEventId != null &&
                    x.StartDate <= toUtc &&
                    (x.EndDate ?? x.StartDate) >= fromUtc)
                .ToListAsync(cancellationToken);
        }
    }
}
