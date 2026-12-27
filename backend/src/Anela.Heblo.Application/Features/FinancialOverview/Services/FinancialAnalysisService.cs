using Anela.Heblo.Application.Features.FinancialOverview;
using Anela.Heblo.Application.Features.FinancialOverview.Model;
using Anela.Heblo.Domain.Accounting.Ledger;
using Anela.Heblo.Domain.Features.FinancialOverview;
using Anela.Heblo.Persistence.Infrastructure.Resilience;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Anela.Heblo.Application.Features.FinancialOverview.Services;

public class FinancialAnalysisService : IFinancialAnalysisService
{
    private readonly ILedgerService _ledgerService;
    private readonly IStockValueService _stockValueService;
    private readonly ILogger<FinancialAnalysisService> _logger;
    private readonly FinancialAnalysisOptions _options;
    private readonly IMemoryCache _memoryCache;
    // Null when the analytics database is not configured: every month is then read live from the ERP.
    private readonly ILedgerMonthlyTotalsReader? _ledgerTotalsReader;

    private const string MONTHLY_DATA_CACHE_KEY_PREFIX = "financial_monthly_data_";
    private const string STOCK_DATA_CACHE_KEY_PREFIX = "financial_stock_data_";
    private const string LAST_REFRESH_CACHE_KEY = "financial_last_refresh";
    // Czech Chart of Accounts: class 5 = expenses (náklady), class 6 = income (výnosy)
    private const string ExpenseAccountClassPrefix = "5";
    private const string IncomeAccountClassPrefix = "6";

    public FinancialAnalysisService(
        ILedgerService ledgerService,
        IStockValueService stockValueService,
        ILogger<FinancialAnalysisService> logger,
        IOptions<FinancialAnalysisOptions> options,
        IMemoryCache memoryCache,
        ILedgerMonthlyTotalsReader? ledgerTotalsReader = null)
    {
        _ledgerTotalsReader = ledgerTotalsReader;
        _ledgerService = ledgerService;
        _stockValueService = stockValueService;
        _logger = logger;
        _options = options.Value;
        _memoryCache = memoryCache;
    }

    private static (decimal income, decimal expenses) CalculatePeriodTotals(
        IEnumerable<LedgerItem> debitItems,
        IEnumerable<LedgerItem> creditItems)
    {
        var debit5 = debitItems.Where(i => i.DebitAccountNumber?.StartsWith(ExpenseAccountClassPrefix) == true).Sum(i => i.Amount);
        var credit5 = creditItems.Where(i => i.CreditAccountNumber?.StartsWith(ExpenseAccountClassPrefix) == true).Sum(i => i.Amount);
        var expenses = debit5 - credit5;

        var credit6 = creditItems.Where(i => i.CreditAccountNumber?.StartsWith(IncomeAccountClassPrefix) == true).Sum(i => i.Amount);
        var debit6 = debitItems.Where(i => i.DebitAccountNumber?.StartsWith(IncomeAccountClassPrefix) == true).Sum(i => i.Amount);
        var income = credit6 - debit6;

        return (income, expenses);
    }

    public async Task<GetFinancialOverviewResponse> GetFinancialOverviewAsync(
        int months,
        bool includeStockData,
        IReadOnlyList<string>? excludedDepartments = null,
        bool includeCurrentMonth = false,
        CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Fetching financial overview for {Months} months, IncludeStock={IncludeStock}, ExcludedDepartments={ExcludedDepartments}, IncludeCurrentMonth={IncludeCurrentMonth}",
            months, includeStockData, excludedDepartments?.Count ?? 0, includeCurrentMonth);

        // Department filter always requires real-time (cache stores undivided totals per month)
        if (excludedDepartments is { Count: > 0 })
        {
            _logger.LogInformation("Department filter active ({Count} excluded), bypassing cache for real-time calculation",
                excludedDepartments.Count);
            return await GetFinancialOverviewRealTimeAsync(months, includeStockData, excludedDepartments, includeCurrentMonth, cancellationToken);
        }

        // Current month requested without department filter: use hybrid path
        // (cache for completed months + real-time for current partial month only)
        if (includeCurrentMonth)
        {
            _logger.LogInformation("Current month requested, using hybrid calculation (cache + real-time current month only)");
            try
            {
                var hybridCacheStatus = GetCacheStatus();
                if (hybridCacheStatus.CachedMonthsCount == 0)
                {
                    _logger.LogInformation("Cache is empty, falling back to full real-time calculation for current month request");
                    return await GetFinancialOverviewRealTimeAsync(months, includeStockData, null, true, cancellationToken);
                }
                return await GetHybridWithCurrentMonthAsync(months, includeStockData, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Hybrid current-month calculation failed, falling back to full real-time");
                return await GetFinancialOverviewRealTimeAsync(months, includeStockData, null, true, cancellationToken);
            }
        }

        try
        {
            var cacheStatus = GetCacheStatus();

            if (cacheStatus.CachedMonthsCount == 0)
            {
                _logger.LogInformation("Cache is empty, using real-time calculation");
                return await GetFinancialOverviewRealTimeAsync(months, includeStockData, null, false, cancellationToken);
            }

            var cachedResponse = GetCachedFinancialOverview(months, includeStockData);

            _logger.LogInformation("Using cached financial data - Last refresh: {LastRefresh}, Cached months: {CachedMonths}",
                cacheStatus.LastRefresh, cacheStatus.CachedMonthsCount);

            return cachedResponse;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to get cached financial data, falling back to real-time calculation");

            // Fallback to real-time calculation if cache fails
            return await GetFinancialOverviewRealTimeAsync(months, includeStockData, null, false, cancellationToken);
        }
    }

    public async Task<GetFinancialComparisonResponse> GetFinancialComparisonAsync(
        int years,
        bool includeStockData,
        IReadOnlyList<string>? excludedDepartments,
        bool includePartialMonth,
        CancellationToken cancellationToken = default)
    {
        var n = Math.Clamp(years, 2, 3);
        var cutoffDate = DateTime.UtcNow.Date.AddDays(-_options.PartialMonthLagDays);
        var anchorYear = cutoffDate.Year;
        var partialMonth = cutoffDate.Month;
        var cutoffDay = cutoffDate.Day;

        var excludedSet = excludedDepartments is { Count: > 0 }
            ? excludedDepartments.ToHashSet(StringComparer.OrdinalIgnoreCase)
            : null;

        _logger.LogInformation(
            "Financial comparison: {Years} years, anchor {AnchorYear}, cutoff {Cutoff:d}, includeStock={Stock}, includePartial={Partial}, deptFilter={Filter}",
            n, anchorYear, cutoffDate, includeStockData, includePartialMonth, excludedSet != null);

        try
        {
            var yearsList = Enumerable.Range(0, n).Select(i => anchorYear - i).ToList();

            var series = new List<YearComparisonSeriesDto>();
            foreach (var year in yearsList)
            {
                var months = await BuildComparisonYearAsync(
                    year, anchorYear, partialMonth, cutoffDay, cutoffDate,
                    includeStockData, includePartialMonth, excludedSet, cancellationToken);
                series.Add(BuildYearSeries(year, months, partialMonth, includeStockData));
            }

            return new GetFinancialComparisonResponse
            {
                Series = series,
                Metadata = new FinancialComparisonMetadataDto
                {
                    CutoffDate = cutoffDate,
                    AnchorYear = anchorYear,
                    PartialMonth = partialMonth,
                    PartialDayOfMonth = cutoffDay,
                    Years = yearsList,
                    IncludeStockData = includeStockData,
                    PartialMonthIncluded = includePartialMonth,
                    LagDays = _options.PartialMonthLagDays
                }
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to build financial comparison for anchor year {AnchorYear}", anchorYear);
            throw;
        }
    }

    private async Task<List<MonthlyFinancialDataDto>> BuildComparisonYearAsync(
        int year, int anchorYear, int partialMonth, int cutoffDay, DateTime cutoffDate,
        bool includeStockData, bool includePartialMonth, HashSet<string>? excludedSet,
        CancellationToken cancellationToken)
    {
        var cells = new List<MonthlyFinancialDataDto>();

        for (int month = 1; month <= 12; month++)
        {
            // Anchor-year months after the partial month are still in the future - no data.
            if (year == anchorYear && month > partialMonth)
                continue;

            var isPartial = month == partialMonth;
            if (isPartial && !includePartialMonth)
                continue;

            var cell = await BuildComparisonCellAsync(
                year, month, isPartial, cutoffDay, cutoffDate,
                includeStockData, excludedSet, cancellationToken);
            cells.Add(cell);
        }

        return cells; // ascending by month
    }

    private async Task<MonthlyFinancialDataDto> BuildComparisonCellAsync(
        int year, int month, bool isPartial, int cutoffDay, DateTime cutoffDate,
        bool includeStockData, HashSet<string>? excludedSet,
        CancellationToken cancellationToken)
    {
        var monthStart = new DateTime(year, month, 1);
        var daysInMonth = DateTime.DaysInMonth(year, month);
        var effectiveDay = isPartial ? Math.Min(cutoffDay, daysInMonth) : daysInMonth;

        // Anchor-year partial cell ends exactly on the cutoff date (matches its time component of 00:00).
        var periodEnd = isPartial ? new DateTime(year, month, effectiveDay) : new DateTime(year, month, daysInMonth);

        // Completed full months without a department filter can be served from the existing cache.
        if (!isPartial && excludedSet == null &&
            TryGetCachedComparisonMonth(year, month, includeStockData, out var cachedCell))
        {
            return cachedCell!;
        }

        decimal income;
        decimal expenses;
        if (isPartial)
        {
            // Partial (current-period) cell: always live, cut at the cutoff day.
            var debitTask = _ledgerService.GetLedgerItems(
                monthStart, periodEnd, debitAccountPrefix: new[] { "5", "6" }, cancellationToken: cancellationToken);
            var creditTask = _ledgerService.GetLedgerItems(
                monthStart, periodEnd, creditAccountPrefix: new[] { "5", "6" }, cancellationToken: cancellationToken);

            await Task.WhenAll(debitTask, creditTask);

            var debitItems = FilterExcludedDepartments(await debitTask, excludedSet);
            var creditItems = FilterExcludedDepartments(await creditTask, excludedSet);

            (income, expenses) = CalculatePeriodTotals(debitItems, creditItems);
        }
        else
        {
            // Completed month: synced ledger (ledger_entry), live ERP only as a gap fallback.
            var totals = await GetMonthTotalsAsync(
                new[] { new MonthYearKey(year, month) }, periodEnd, excludedSet, cancellationToken);
            (income, expenses) = totals[new MonthYearKey(year, month)];
        }

        MonthlyStockChange? stockChange = null;
        if (includeStockData)
        {
            stockChange = isPartial
                ? await _stockValueService.GetStockValueChangeForPeriodAsync(monthStart, periodEnd, cancellationToken)
                : (await _stockValueService.GetStockValueChangesAsync(monthStart, periodEnd, cancellationToken))
                    .FirstOrDefault();
        }

        var dto = MapToDto(year, month, income, expenses, stockChange, includeStockData);
        if (isPartial)
        {
            dto.IsPartial = true;
            dto.PartialDayOfMonth = effectiveDay;
        }
        return dto;
    }

    private bool TryGetCachedComparisonMonth(
        int year, int month, bool includeStockData, out MonthlyFinancialDataDto? dto)
    {
        dto = null;

        var monthlyKey = $"{MONTHLY_DATA_CACHE_KEY_PREFIX}{year}_{month}";
        if (!_memoryCache.TryGetValue(monthlyKey, out var value) || value is not MonthlyFinancialData data)
            return false;

        MonthlyStockChange? stock = null;
        if (includeStockData)
        {
            var stockKey = $"{STOCK_DATA_CACHE_KEY_PREFIX}{year}_{month}";
            if (_memoryCache.TryGetValue(stockKey, out var s) && s is MonthlyStockChange sc)
                stock = sc;
        }

        dto = MapToDto(data.Year, data.Month, data.Income, data.Expenses, stock, includeStockData);
        return true;
    }

    private static IEnumerable<LedgerItem> FilterExcludedDepartments(
        IList<LedgerItem> items, HashSet<string>? excludedSet)
        => excludedSet == null
            ? items
            : items.Where(item => item.Department == null || !excludedSet.Contains(item.Department));

    private static YearComparisonSeriesDto BuildYearSeries(
        int year, List<MonthlyFinancialDataDto> months, int partialMonth, bool includeStockData)
    {
        var ytdCells = months.Where(m => m.Month <= partialMonth).ToList();

        return new YearComparisonSeriesDto
        {
            Year = year,
            Months = months,
            YtdIncome = ytdCells.Sum(m => m.Income),
            YtdExpenses = ytdCells.Sum(m => m.Expenses),
            YtdFinancialBalance = ytdCells.Sum(m => m.FinancialBalance),
            YtdStockValueChange = includeStockData ? ytdCells.Sum(m => m.TotalStockValueChange ?? 0) : (decimal?)null,
            YtdTotalBalance = includeStockData ? ytdCells.Sum(m => m.TotalBalance ?? m.FinancialBalance) : (decimal?)null
        };
    }

    public async Task RefreshFinancialDataAsync(
        DateTime? startDate,
        DateTime? endDate,
        CancellationToken cancellationToken = default)
    {
        var lastRefresh = _memoryCache.Get<DateTime?>(LAST_REFRESH_CACHE_KEY) ?? DateTime.MinValue;
        if (DateTime.UtcNow - lastRefresh < TimeSpan.FromMinutes(10)) // Prevent too frequent refreshes
        {
            _logger.LogDebug("Skipping refresh, last refresh was too recent");
            return;
        }

        try
        {
            endDate ??= new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1).AddDays(-1); // Last day of previous month
            startDate ??= endDate.Value.AddMonths(-_options.MonthsToCache + 1);

            _logger.LogInformation("Starting financial analysis data refresh from {StartDate} to {EndDate}", startDate, endDate);

            // Month keys newest to oldest.
            var monthKeys = new List<MonthYearKey>();
            for (var currentDate = endDate.Value; currentDate >= startDate; currentDate = new DateTime(currentDate.Year, currentDate.Month, 1).AddMonths(-1))
                monthKeys.Add(new MonthYearKey(currentDate.Year, currentDate.Month));

            if (monthKeys.Count == 0)
                return;

            // One aggregation over the whole range (the synced ledger is read with a single query) instead of one
            // query set per month; this avoids piling ~30 queries on a database that is already slow.
            var rangeEnd = new DateTime(monthKeys[0].Year, monthKeys[0].Month, DateTime.DaysInMonth(monthKeys[0].Year, monthKeys[0].Month));
            Dictionary<MonthYearKey, (decimal Income, decimal Expenses)> totals;
            try
            {
                totals = await GetMonthTotalsAsync(monthKeys, rangeEnd, null, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Failed to refresh financial analysis data: reading monthly totals failed");
                return;
            }

            // Stock changes stay per month, sequentially from newest to oldest, to avoid overloading the target system.
            foreach (var key in monthKeys)
            {
                var monthStart = new DateTime(key.Year, key.Month, 1);
                var monthEnd = monthStart.AddMonths(1).AddDays(-1);
                await RefreshMonthlyDataAsync(key, monthStart, monthEnd, totals[key], cancellationToken);
            }

            // Cache the last refresh time
            _memoryCache.Set(LAST_REFRESH_CACHE_KEY, DateTime.UtcNow, TimeSpan.FromHours(24));

            _logger.LogInformation("Financial analysis data refresh completed successfully");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to refresh financial analysis data");
            throw;
        }
    }

    private FinancialAnalysisCacheStatus GetCacheStatus()
    {
        var lastRefresh = _memoryCache.Get<DateTime?>(LAST_REFRESH_CACHE_KEY) ?? DateTime.MinValue;

        // Count cached monthly data by attempting to get cache statistics
        // Since IMemoryCache doesn't provide a direct count, we'll estimate based on recent months
        var estimatedCachedMonths = 0;
        var estimatedCachedStockMonths = 0;

        // Check last 24 months to estimate cache contents
        var currentDate = DateTime.UtcNow;
        for (int i = 0; i < 24; i++)
        {
            var checkDate = currentDate.AddMonths(-i);
            var key = new MonthYearKey(checkDate.Year, checkDate.Month);

            if (_memoryCache.TryGetValue($"{MONTHLY_DATA_CACHE_KEY_PREFIX}{key.Year}_{key.Month}", out _))
                estimatedCachedMonths++;

            if (_memoryCache.TryGetValue($"{STOCK_DATA_CACHE_KEY_PREFIX}{key.Year}_{key.Month}", out _))
                estimatedCachedStockMonths++;
        }

        return new FinancialAnalysisCacheStatus
        {
            LastRefresh = lastRefresh,
            CachedMonthsCount = estimatedCachedMonths,
            CachedStockMonthsCount = estimatedCachedStockMonths,
        };
    }

    private async Task RefreshMonthlyDataAsync(
        MonthYearKey key,
        DateTime monthStart,
        DateTime monthEnd,
        (decimal Income, decimal Expenses) monthTotals,
        CancellationToken cancellationToken)
    {
        try
        {
            _logger.LogDebug("Refreshing data for {Year}-{Month:D2}", key.Year, key.Month);

            var (income, expenses) = monthTotals;
            var stockChanges = await _stockValueService.GetStockValueChangesAsync(
                monthStart, monthEnd, cancellationToken);

            // Cache the monthly financial data
            var monthlyData = new MonthlyFinancialData
            {
                Year = key.Year,
                Month = key.Month,
                Income = income,
                Expenses = expenses
            };

            // Cache the monthly financial data with 24 hour expiration
            var monthlyDataCacheKey = $"{MONTHLY_DATA_CACHE_KEY_PREFIX}{key.Year}_{key.Month}";
            _memoryCache.Set(monthlyDataCacheKey, monthlyData, TimeSpan.FromHours(24));

            // Cache stock data if available
            var stockChange = stockChanges.FirstOrDefault();
            if (stockChange != null)
            {
                var stockDataCacheKey = $"{STOCK_DATA_CACHE_KEY_PREFIX}{key.Year}_{key.Month}";
                _memoryCache.Set(stockDataCacheKey, stockChange, TimeSpan.FromHours(24));
            }

            _logger.LogDebug("Cached data for {Year}-{Month:D2}: Income={Income:C}, Expenses={Expenses:C}",
                key.Year, key.Month, income, expenses);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to refresh monthly data for {Year}-{Month:D2}",
                monthStart.Year, monthStart.Month);
        }
    }

    private async Task<GetFinancialOverviewResponse> GetHybridWithCurrentMonthAsync(
        int months,
        bool includeStockData,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var currentMonthStart = new DateTime(now.Year, now.Month, 1);
        var currentMonthEnd = now.Date;

        _logger.LogInformation(
            "Fetching current month ({Year}-{Month:D2}) data in real-time, serving {CompletedMonths} completed month(s) from cache",
            now.Year, now.Month, months - 1);

        // Fetch only the current (partial) month in parallel — narrow query instead of full date range
        var debitItemsTask = _ledgerService.GetLedgerItems(
            currentMonthStart,
            currentMonthEnd,
            debitAccountPrefix: new[] { "5", "6" },
            cancellationToken: cancellationToken);

        var creditItemsTask = _ledgerService.GetLedgerItems(
            currentMonthStart,
            currentMonthEnd,
            creditAccountPrefix: new[] { "5", "6" },
            cancellationToken: cancellationToken);

        var stockChangesTask = includeStockData
            ? _stockValueService.GetStockValueChangesAsync(currentMonthStart, currentMonthEnd, cancellationToken)
            : Task.FromResult<IReadOnlyList<MonthlyStockChange>>(new List<MonthlyStockChange>());

        await Task.WhenAll(debitItemsTask, creditItemsTask, stockChangesTask);

        var debitItems = await debitItemsTask;
        var creditItems = await creditItemsTask;
        var stockChanges = await stockChangesTask;

        // Compute income/expenses for current month
        var (income, expenses) = CalculatePeriodTotals(debitItems, creditItems);

        var stockChange = stockChanges.FirstOrDefault();
        var currentMonthDto = MapToDto(now.Year, now.Month, income, expenses, stockChange, includeStockData);

        // Get cached data for completed months (months-1 most recent completed months)
        var completedData = months > 1
            ? GetCachedFinancialOverview(months - 1, includeStockData).Data
            : new List<MonthlyFinancialDataDto>();

        // Merge: current month first (most recent), then completed months in descending order
        var allData = new List<MonthlyFinancialDataDto> { currentMonthDto };
        allData.AddRange(completedData);

        _logger.LogInformation(
            "Hybrid financial overview ready: 1 real-time month + {CompletedCount} cached month(s)",
            completedData.Count);

        return new GetFinancialOverviewResponse
        {
            Data = allData,
            Summary = BuildSummary(allData, includeStockData)
        };
    }

    private GetFinancialOverviewResponse GetCachedFinancialOverview(int months, bool includeStockData)
    {
        var endDate = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1).AddDays(-1);
        var startDate = endDate.AddMonths(-months + 1);
        startDate = new DateTime(startDate.Year, startDate.Month, 1);

        var monthlyData = new List<MonthlyFinancialDataDto>();
        var currentDate = startDate;

        while (currentDate <= endDate)
        {
            var key = new MonthYearKey(currentDate.Year, currentDate.Month);

            // Get cached data or return zeros if not available
            var monthlyDataCacheKey = $"{MONTHLY_DATA_CACHE_KEY_PREFIX}{key.Year}_{key.Month}";
            var cachedFinancialData = _memoryCache.TryGetValue(monthlyDataCacheKey, out var financialData) && financialData is MonthlyFinancialData data
                ? data
                : new MonthlyFinancialData { Year = key.Year, Month = key.Month, Income = 0, Expenses = 0 };

            MonthlyStockChange? cachedStockData = null;
            if (includeStockData)
            {
                var stockDataCacheKey = $"{STOCK_DATA_CACHE_KEY_PREFIX}{key.Year}_{key.Month}";
                if (_memoryCache.TryGetValue(stockDataCacheKey, out var stockData) && stockData is MonthlyStockChange stockChange)
                {
                    cachedStockData = stockChange;
                }
            }

            monthlyData.Add(MapToDto(
                cachedFinancialData.Year,
                cachedFinancialData.Month,
                cachedFinancialData.Income,
                cachedFinancialData.Expenses,
                cachedStockData,
                includeStockData));

            currentDate = currentDate.AddMonths(1);
        }

        var orderedData = monthlyData.OrderByDescending(d => d.Year).ThenByDescending(d => d.Month).ToList();

        return new GetFinancialOverviewResponse
        {
            Data = orderedData,
            Summary = BuildSummary(orderedData, includeStockData)
        };
    }

    private async Task<GetFinancialOverviewResponse> GetFinancialOverviewRealTimeAsync(
        int months,
        bool includeStockData,
        IReadOnlyList<string>? excludedDepartments,
        bool includeCurrentMonth,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        // When including current month, use today as end date; otherwise last day of previous month
        var endDate = includeCurrentMonth
            ? now.Date
            : new DateTime(now.Year, now.Month, 1).AddDays(-1);

        // Calculate startDate - go back the requested number of months from the end date
        var startDate = endDate.AddMonths(-months + 1);
        startDate = new DateTime(startDate.Year, startDate.Month, 1);

        _logger.LogInformation("Performing real-time financial calculation for {Months} months from {StartDate} to {EndDate}",
            months, startDate, endDate);

        var excludedSet = excludedDepartments is { Count: > 0 }
            ? excludedDepartments.ToHashSet(StringComparer.OrdinalIgnoreCase)
            : null;

        var monthKeys = new List<MonthYearKey>();
        for (var d = startDate; d <= endDate; d = d.AddMonths(1))
            monthKeys.Add(new MonthYearKey(d.Year, d.Month));

        // Completed months come from the synced ledger (ledger_entry); only the current (partial) month
        // and months missing from the sync are read live from the ERP. Stock changes are fetched in parallel.
        var totalsTask = GetMonthTotalsAsync(monthKeys, endDate, excludedSet, cancellationToken);

        var stockChangesTask = includeStockData
            ? _stockValueService.GetStockValueChangesAsync(startDate, endDate, cancellationToken)
            : Task.FromResult<IReadOnlyList<MonthlyStockChange>>(new List<MonthlyStockChange>());

        await Task.WhenAll(totalsTask, stockChangesTask);

        var totals = await totalsTask;
        var stockChanges = await stockChangesTask;

        // Create lookup for stock changes by year/month for efficient access
        var stockChangesList = stockChanges.ToList();
        var stockChangesLookup = stockChangesList.ToDictionary(sc => new { sc.Year, sc.Month }, sc => sc);

        var monthlyData = monthKeys.Select(k => new MonthlyFinancialData
        {
            Year = k.Year,
            Month = k.Month,
            Income = totals[k].Income,
            Expenses = totals[k].Expenses
        }).ToList();

        var orderedData = monthlyData.OrderByDescending(d => d.Year).ThenByDescending(d => d.Month)
            .Select(d =>
            {
                var stockChangeData = stockChangesLookup.TryGetValue(new { d.Year, d.Month }, out var stockChange)
                    ? stockChange
                    : null;
                return MapToDto(d.Year, d.Month, d.Income, d.Expenses, stockChangeData, includeStockData);
            }).ToList();

        var response = new GetFinancialOverviewResponse
        {
            Data = orderedData,
            Summary = BuildSummary(orderedData, includeStockData)
        };

        _logger.LogInformation("Real-time financial overview generated with {Count} months of data", response.Data.Count);

        return response;
    }

    /// <summary>
    /// Income and expenses per month. Completed months are aggregated from the synced ledger
    /// (<c>flexi_raw.ledger_entry</c>, as fresh as the nightly sync). A completed month is read live from the ERP when
    /// it has no synced row, when the ledger sync watermark is missing or has not passed the month's end, or when the
    /// analytics database is not configured; the current month is always read live.
    /// Department exclusion matches the live path: rows without a cost centre are always kept.
    /// </summary>
    /// <param name="liveEnd">Last day to read live, e.g. today for a partial current month.</param>
    private async Task<Dictionary<MonthYearKey, (decimal Income, decimal Expenses)>> GetMonthTotalsAsync(
        IReadOnlyList<MonthYearKey> months,
        DateTime liveEnd,
        HashSet<string>? excludedSet,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<MonthYearKey, (decimal Income, decimal Expenses)>();
        if (months.Count == 0)
            return result;

        var now = DateTime.UtcNow;
        var currentMonth = new MonthYearKey(now.Year, now.Month);
        var completed = months.Where(m => m.Year * 12 + m.Month < currentMonth.Year * 12 + currentMonth.Month).ToList();

        var covered = new HashSet<MonthYearKey>();
        // Why a completed month is not trusted to the synced ledger (reconciliation check), per month; used in the warning.
        var untrustedReasons = new Dictionary<MonthYearKey, string>();
        // Set when reading the synced ledger failed (timeout or other error), so the warning names the real cause.
        string? readFailureReason = null;
        if (_ledgerTotalsReader != null && completed.Count > 0)
        {
            try
            {
                var first = completed.Min(m => new DateOnly(m.Year, m.Month, 1));
                var lastKey = completed.OrderBy(m => m.Year).ThenBy(m => m.Month).Last();
                var last = new DateOnly(lastKey.Year, lastKey.Month, DateTime.DaysInMonth(lastKey.Year, lastKey.Month));

                await CollectUntrustedMonthsAsync(_ledgerTotalsReader, completed, first, last, untrustedReasons, cancellationToken);

                var rows = await _ledgerTotalsReader.GetDailyTotalsAsync(first, last, cancellationToken);
                var syncedUpTo = await _ledgerTotalsReader.GetSyncedUpToAsync(cancellationToken);
                foreach (var byMonth in rows.GroupBy(r => new MonthYearKey(r.Date.Year, r.Date.Month)))
                {
                    if (!completed.Contains(byMonth.Key) || byMonth.Sum(r => r.RowCount) == 0)
                        continue;

                    // Reconciliation with the ERP is missing, failed or stale: do not trust the synced rows.
                    if (untrustedReasons.ContainsKey(byMonth.Key))
                        continue;

                    // The month counts as synced only once a successful sync has run past its end.
                    var nextMonthStart = new DateTimeOffset(new DateTime(byMonth.Key.Year, byMonth.Key.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(1));
                    if (syncedUpTo == null || syncedUpTo.Value < nextMonthStart)
                        continue;

                    var kept = excludedSet == null
                        ? byMonth.ToList()
                        : byMonth.Where(r => r.CostCenter == null || !excludedSet.Contains(r.CostCenter)).ToList();

                    result[byMonth.Key] = (
                        Income: kept.Sum(r => r.CreditClass6) - kept.Sum(r => r.DebitClass6),
                        Expenses: kept.Sum(r => r.DebitClass5) - kept.Sum(r => r.CreditClass5));
                    covered.Add(byMonth.Key);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Reading completed months from the synced ledger failed, falling back to live ERP data");
                readFailureReason = TransientErrorClassifier.IsTimeout(ex)
                    ? "synced ledger read timed out"
                    : $"synced ledger read failed ({ex.GetType().Name})";
                result.Clear();
                covered.Clear();
                untrustedReasons.Clear();
            }

            var gaps = completed.Where(m => !covered.Contains(m)).ToList();
            if (gaps.Count > 0)
            {
                _logger.LogWarning(
                    "Synced ledger is missing, not fully synced or not reconciled for {GapCount} completed month(s) ({Gaps}); reading them live from the ERP",
                    gaps.Count,
                    string.Join("; ", gaps.Select(g =>
                        $"{g.Year}-{g.Month:D2}: {(untrustedReasons.TryGetValue(g, out var reason) ? reason : readFailureReason ?? "no synced rows or ledger sync not past the month end")}")));
            }
        }

        // Everything not served from the synced ledger is read live, one query pair per run of consecutive months.
        var live = months.Where(m => !covered.Contains(m)).OrderBy(m => m.Year).ThenBy(m => m.Month).ToList();
        var runStart = 0;
        while (runStart < live.Count)
        {
            var runEnd = runStart;
            while (runEnd + 1 < live.Count && IsNextMonth(live[runEnd], live[runEnd + 1]))
                runEnd++;

            var from = new DateTime(live[runStart].Year, live[runStart].Month, 1);
            var lastOfRun = live[runEnd];
            var to = new DateTime(lastOfRun.Year, lastOfRun.Month, DateTime.DaysInMonth(lastOfRun.Year, lastOfRun.Month));
            if (to > liveEnd)
                to = liveEnd;

            var debitTask = _ledgerService.GetLedgerItems(
                from, to, debitAccountPrefix: new[] { "5", "6" }, cancellationToken: cancellationToken);
            var creditTask = _ledgerService.GetLedgerItems(
                from, to, creditAccountPrefix: new[] { "5", "6" }, cancellationToken: cancellationToken);
            await Task.WhenAll(debitTask, creditTask);

            var debitItems = FilterExcludedDepartments(await debitTask, excludedSet).ToList();
            var creditItems = FilterExcludedDepartments(await creditTask, excludedSet).ToList();

            for (var i = runStart; i <= runEnd; i++)
            {
                var m = live[i];
                var monthStart = new DateTime(m.Year, m.Month, 1);
                var monthEnd = monthStart.AddMonths(1).AddDays(-1);
                result[m] = CalculatePeriodTotals(
                    debitItems.Where(item => item.Date >= monthStart && item.Date <= monthEnd),
                    creditItems.Where(item => item.Date >= monthStart && item.Date <= monthEnd));
            }

            runStart = runEnd + 1;
        }

        return result;
    }

    /// <summary>
    /// A completed month is trusted when its latest ledger reconciliation is OK/REPAIRED and not older than
    /// <see cref="FinancialAnalysisOptions.TrustedCheckMaxAgeDays"/>. Fills <paramref name="untrustedReasons"/> for the rest.
    /// When the check table cannot be read, nothing is marked untrusted (zero-row rule only) and a warning is logged.
    /// </summary>
    private async Task CollectUntrustedMonthsAsync(
        ILedgerMonthlyTotalsReader reader,
        IReadOnlyList<MonthYearKey> completed,
        DateOnly first,
        DateOnly last,
        Dictionary<MonthYearKey, string> untrustedReasons,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<LedgerMonthCheckResult> checks;
        try
        {
            checks = await reader.GetMonthChecksAsync(first, last, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Ledger month checks cannot be read; trusting synced completed months by row presence only");
            return;
        }

        var latest = checks
            .GroupBy(c => new MonthYearKey(c.Month.Year, c.Month.Month))
            .ToDictionary(g => g.Key, g => g.OrderByDescending(c => c.CheckedAt).First());
        var maxAge = TimeSpan.FromDays(_options.TrustedCheckMaxAgeDays);
        var now = DateTimeOffset.UtcNow;

        foreach (var month in completed)
        {
            if (!latest.TryGetValue(month, out var check))
                untrustedReasons[month] = "no reconciliation check";
            else if (check.Status != LedgerMonthCheckResult.StatusOk && check.Status != LedgerMonthCheckResult.StatusRepaired)
                untrustedReasons[month] = $"reconciliation {check.Status}";
            else if (now - check.CheckedAt > maxAge)
                untrustedReasons[month] = $"reconciliation stale (checked {check.CheckedAt:yyyy-MM-dd})";
        }
    }

    private static bool IsNextMonth(MonthYearKey a, MonthYearKey b)
        => (b.Year * 12 + b.Month) - (a.Year * 12 + a.Month) == 1;

    private static FinancialSummaryDto BuildSummary(List<MonthlyFinancialDataDto> data, bool includeStockData)
    {
        return new FinancialSummaryDto
        {
            TotalIncome = data.Sum(d => d.Income),
            TotalExpenses = data.Sum(d => d.Expenses),
            TotalBalance = data.Sum(d => d.FinancialBalance),
            AverageMonthlyIncome = data.Any() ? data.Average(d => d.Income) : 0,
            AverageMonthlyExpenses = data.Any() ? data.Average(d => d.Expenses) : 0,
            AverageMonthlyBalance = data.Any() ? data.Average(d => d.FinancialBalance) : 0,
            StockSummary = includeStockData ? CreateStockSummary(data) : null
        };
    }

    private static StockSummaryDto CreateStockSummary(List<MonthlyFinancialDataDto> monthlyData)
    {
        var totalStockChange = monthlyData.Sum(d => d.TotalStockValueChange ?? 0);
        var averageStockChange = monthlyData.Any() ? monthlyData.Average(d => d.TotalStockValueChange ?? 0) : 0;
        var totalFinancialBalance = monthlyData.Sum(d => d.FinancialBalance);
        var averageFinancialBalance = monthlyData.Any() ? monthlyData.Average(d => d.FinancialBalance) : 0;

        return new StockSummaryDto
        {
            TotalStockValueChange = totalStockChange,
            AverageMonthlyStockChange = averageStockChange,
            TotalBalanceWithStock = totalFinancialBalance + totalStockChange,
            AverageMonthlyTotalBalance = averageFinancialBalance + averageStockChange
        };
    }

    private static MonthlyFinancialDataDto MapToDto(
        int year,
        int month,
        decimal income,
        decimal expenses,
        MonthlyStockChange? stockChange,
        bool includeStockData)
    {
        var financialBalance = income - expenses;
        return new MonthlyFinancialDataDto
        {
            Year = year,
            Month = month,
            MonthYearDisplay = $"{month:D2}/{year}",
            Income = income,
            Expenses = expenses,
            FinancialBalance = financialBalance,
            StockChanges = includeStockData && stockChange != null
                ? new StockChangeDto
                {
                    Materials = stockChange.StockChanges.Materials,
                    SemiProducts = stockChange.StockChanges.SemiProducts,
                    Products = stockChange.StockChanges.Products
                }
                : null,
            TotalStockValueChange = includeStockData
                ? (stockChange?.TotalStockValueChange ?? 0)
                : null,
            TotalBalance = includeStockData
                ? financialBalance + (stockChange?.TotalStockValueChange ?? 0)
                : null
        };
    }
}

public record MonthYearKey(int Year, int Month);