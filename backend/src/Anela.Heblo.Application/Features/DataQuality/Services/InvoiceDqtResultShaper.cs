using Anela.Heblo.Application.Features.DataQuality.Contracts;
using Anela.Heblo.Application.Features.DataQuality.UseCases.GetDqtRunDetail;
using Anela.Heblo.Domain.Features.DataQuality;
using AutoMapper;

namespace Anela.Heblo.Application.Features.DataQuality.Services;

public class InvoiceDqtResultShaper : IDqtResultShaper
{
    private readonly IDqtRunRepository _repository;
    private readonly IMapper _mapper;

    public InvoiceDqtResultShaper(IDqtRunRepository repository, IMapper mapper)
    {
        _repository = repository;
        _mapper = mapper;
    }

    public bool CanHandle(DqtTestType testType) => testType == DqtTestType.IssuedInvoiceComparison;

    public async Task ShapeAsync(DqtRun run, GetDqtRunDetailResponse response, int page, int pageSize, CancellationToken ct = default)
    {
        var results = await _repository.GetInvoiceResultsAsync(run.Id, page, pageSize, ct);
        response.Results = _mapper.Map<List<InvoiceDqtResultDto>>(results);
    }
}
