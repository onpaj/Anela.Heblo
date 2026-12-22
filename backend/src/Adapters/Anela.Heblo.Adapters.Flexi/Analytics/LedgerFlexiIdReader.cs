using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Rem.FlexiBeeSDK.Client;

namespace Anela.Heblo.Adapters.Flexi.Analytics;

/// <summary>The journal-line IDs FlexiBee holds for an accounting-date range, plus its own row count.</summary>
/// <param name="Ids">Every <c>idUcetniDenik</c> returned by the paged listing (duplicates kept, so callers can detect them).</param>
/// <param name="RowCount">FlexiBee's <c>@rowCount</c> for the same filter.</param>
public sealed record LedgerFlexiIdList(IReadOnlyList<long> Ids, int RowCount);

/// <summary>
/// Lists the ledger-line IDs FlexiBee has for a date range. Implementations must <b>throw</b> when a read
/// fails or the answer cannot be parsed: unlike the SDK clients, which log and return an empty list, an
/// empty result here has to mean "FlexiBee really has no rows".
/// </summary>
public interface ILedgerFlexiIdReader
{
    /// <param name="maxRows">
    /// Sanity cap on FlexiBee's <c>@rowCount</c>, checked right after the first page. When it is exceeded the
    /// method throws <see cref="LedgerMonthTooLargeException"/> without reading further pages.
    /// </param>
    Task<LedgerFlexiIdList> ListIdsAsync(DateOnly from, DateOnly to, int? maxRows = null, CancellationToken ct = default);
}

/// <summary>FlexiBee reports more rows for a month than the configured sanity cap allows.</summary>
public sealed class LedgerMonthTooLargeException(int rowCount, int maxRows)
    : Exception($"FlexiBee reports {rowCount} rows for the month, above the sanity cap of {maxRows}; the rest was not read and nothing was changed.")
{
    public int RowCount { get; } = rowCount;
    public int MaxRows { get; } = maxRows;
}

/// <summary>
/// Raw-HTTP reader for <c>ucetni-denik</c> IDs. The SDK (0.1.144) has no ID-only or row-count call, and
/// its <c>ILedgerClient</c> swallows errors into an empty list, which is exactly what a reconciliation
/// must not be exposed to. Facts verified live against the company file (issue #4770): the filter
/// <c>(datUcto between 'YYYY-MM-DD' 'YYYY-MM-DD')</c> works <b>in the URL path</b> (the query-string form is ignored on staging), <c>add-row-count=true</c> returns
/// <c>@rowCount</c>, <c>detail=custom:idUcetniDenik</c> returns only the ID, and a month needs 3-6 calls
/// at <c>limit=5000</c>. Filtering BY an <c>idUcetniDenik</c> value does not work (the IDs exceed int32).
/// </summary>
public sealed class LedgerFlexiIdReader : ILedgerFlexiIdReader
{
    private const int MaxPages = 1000;

    private readonly FlexiBeeSettings _connection;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly FlexiLedgerReconcileOptions _options;

    public LedgerFlexiIdReader(
        FlexiBeeSettings connection,
        IHttpClientFactory httpClientFactory,
        IOptions<FlexiLedgerReconcileOptions> options)
    {
        _connection = connection;
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
    }

    public async Task<LedgerFlexiIdList> ListIdsAsync(DateOnly from, DateOnly to, int? maxRows = null, CancellationToken ct = default)
    {
        var pageSize = Math.Max(1, _options.IdPageSize);
        // The filter goes in the URL PATH, like the SDK does (`ucetni-denik/(filter).json`). The query-string form
        // `?filter=...` is silently ignored on the staging company file (it returns the unfiltered @rowCount,
        // 601281 rows) and a first-page @rowCount above the cap then ends the month as FAILED_GUARD.
        var filter = $"(datUcto between '{from:yyyy-MM-dd}' '{to:yyyy-MM-dd}')";
        var baseUrl = $"{_connection.Server.TrimEnd('/')}/c/{_connection.Company}/ucetni-denik/{Uri.EscapeDataString(filter)}.json"
                      + $"?detail=custom:idUcetniDenik&add-row-count=true&limit={pageSize}";

        using var client = _httpClientFactory.CreateClient(nameof(LedgerFlexiIdReader));
        client.Timeout = TimeSpan.FromMinutes(2);

        var ids = new List<long>();
        int? rowCount = null;

        for (var page = 0; page < MaxPages; page++)
        {
            var (pageIds, pageRowCount) = await ReadPageAsync(client, $"{baseUrl}&start={ids.Count}", ct);

            if (rowCount is null)
                rowCount = pageRowCount;
            else if (rowCount != pageRowCount)
                throw new InvalidOperationException(
                    $"FlexiBee @rowCount changed from {rowCount} to {pageRowCount} while the ID list was being read.");

            if (page == 0 && maxRows is { } cap && rowCount.Value > cap)
                throw new LedgerMonthTooLargeException(rowCount.Value, cap);

            ids.AddRange(pageIds);

            // An empty page ends the walk; a short ledger (or a lying server) is caught by the caller
            // comparing ids.Count with RowCount, never by assuming the listing was complete here.
            if (pageIds.Count == 0 || ids.Count >= rowCount.Value)
                return new LedgerFlexiIdList(ids, rowCount.Value);

            if (_options.ThrottleMilliseconds > 0)
                await Task.Delay(_options.ThrottleMilliseconds, ct);
        }

        throw new InvalidOperationException($"FlexiBee ID list for {from:O}..{to:O} exceeded {MaxPages} pages.");
    }

    private async Task<(List<long> Ids, int RowCount)> ReadPageAsync(HttpClient client, string url, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{_connection.Login}:{_connection.Password}")));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var response = await client.SendAsync(request, ct);
        var body = await response.Content.ReadAsStringAsync(ct);

        if (!response.IsSuccessStatusCode)
        {
            // Body is cut: FlexiBee error pages can echo the request, and nothing here needs more.
            var snippet = body.Length > 300 ? body[..300] : body;
            throw new HttpRequestException(
                $"FlexiBee ucetni-denik ID list failed with {(int)response.StatusCode}: {snippet}", null, response.StatusCode);
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement.GetProperty("winstrom");

            var rowCount = int.Parse(root.GetProperty("@rowCount").GetString()
                ?? throw new FormatException("@rowCount is null"), CultureInfo.InvariantCulture);

            var ids = new List<long>();
            foreach (var row in root.GetProperty("ucetni-denik").EnumerateArray())
            {
                var idElement = row.GetProperty("idUcetniDenik");
                ids.Add(idElement.ValueKind == JsonValueKind.Number
                    ? idElement.GetInt64()
                    : long.Parse(idElement.GetString() ?? "", NumberStyles.Integer, CultureInfo.InvariantCulture));
            }

            return (ids, rowCount);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or FormatException or InvalidOperationException)
        {
            throw new InvalidOperationException(
                $"FlexiBee ucetni-denik ID list response could not be parsed: {ex.Message}", ex);
        }
    }
}
