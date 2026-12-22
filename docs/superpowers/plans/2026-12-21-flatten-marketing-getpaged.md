# Flatten IMarketingActionRepository.GetPagedAsync (#4189)

Goal: remove `MarketingActionQueryCriteria` (a pagination/filter bag in Domain) and pass primitive parameters, as `IArticleRepository` does. Application cannot be referenced from Domain, so moving the class there is not possible.

Steps:
1. Change `IMarketingActionRepository.GetPagedAsync` to primitive parameters (page, pageSize, searchTerm, actionType, four date bounds, productCodePrefix, includeDeleted, ct).
2. Update `MarketingActionRepository` (query logic unchanged).
3. `GetMarketingActionsHandler` calls the repository directly with request fields.
4. Delete `MarketingActionQueryCriteria`; update handler and repository tests.
5. Validate: `dotnet build`, `dotnet format`, Marketing tests.
