using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
using Rajex.Infrastructure.Services;
using Rajex.Infrastructure.Services.Banking;

namespace Rajex.Api.Controllers;

/// <summary>Bank statements, matching and the bank reconciliation statement (add ?format=csv to download it).</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/bank")]
public class BankReconciliationController(BankReconciliationService svc) : ControllerBase
{
    private Actor Actor => HttpContext.GetActor();

    [HttpGet("accounts")] public Task<List<BankAccountSummary>> Accounts(Guid companyId, CancellationToken ct) => svc.AccountsAsync(Actor, ct);
    [HttpGet("provider")] public BankingProviderStatus Provider(Guid companyId) => svc.ProviderStatus(Actor);

    [HttpGet("accounts/{accountId:guid}/statements")]
    public Task<List<StatementSummary>> Statements(Guid companyId, Guid accountId, CancellationToken ct) => svc.StatementsAsync(Actor, accountId, ct);

    [HttpGet("statements/{id:guid}/lines")]
    public Task<List<StatementLineView>> Lines(Guid companyId, Guid id, CancellationToken ct) => svc.StatementLinesAsync(Actor, id, ct);

    [HttpPost("statements/preview"), RequestSizeLimit(4_500_000)]
    public Task<StatementPreview> Preview(Guid companyId, StatementPreviewInput b, CancellationToken ct) => svc.PreviewAsync(Actor, b, ct);

    [HttpPost("statements"), RequestSizeLimit(4_500_000)]
    public Task<StatementSummary> Import(Guid companyId, StatementImportInput b, CancellationToken ct) => svc.ImportAsync(Actor, b, ct);

    [HttpPost("statements/fetch")]
    public Task<StatementSummary> Fetch(Guid companyId, FetchStatementInput b, CancellationToken ct) => svc.FetchAsync(Actor, b, ct);

    [HttpDelete("statements/{id:guid}")]
    public async Task<IActionResult> DeleteStatement(Guid companyId, Guid id, CancellationToken ct)
    {
        await svc.DeleteStatementAsync(Actor, id, ct);
        return NoContent();
    }

    [HttpGet("accounts/{accountId:guid}/workspace")]
    public Task<ReconciliationWorkspace> Workspace(Guid companyId, Guid accountId, DateOnly from, DateOnly to, CancellationToken ct) =>
        svc.WorkspaceAsync(Actor, accountId, from, to, ct);

    [HttpGet("accounts/{accountId:guid}/suggestions")]
    public Task<List<MatchSuggestion>> Suggestions(Guid companyId, Guid accountId, DateOnly from, DateOnly to, CancellationToken ct) =>
        svc.SuggestAsync(Actor, accountId, from, to, ct);

    [HttpPost("matches")] public Task<MatchView> Match(Guid companyId, MatchInput b, CancellationToken ct) => svc.MatchAsync(Actor, b, ct);

    [HttpPost("matches/accept")]
    public async Task<object> Accept(Guid companyId, AcceptSuggestionsInput b, CancellationToken ct) => new { matched = await svc.AcceptAsync(Actor, b, ct) };

    [HttpDelete("matches/{id:guid}")]
    public async Task<IActionResult> Unmatch(Guid companyId, Guid id, CancellationToken ct)
    {
        await svc.UnmatchAsync(Actor, id, ct);
        return NoContent();
    }

    [HttpGet("accounts/{accountId:guid}/reconciliation")]
    public async Task<IActionResult> Reconciliation(Guid companyId, Guid accountId, DateOnly asOf, string? format, CancellationToken ct)
    {
        var r = await svc.StatementAsync(Actor, accountId, asOf, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        IEnumerable<object[]> Items(string section, List<ReconItem> items) => items.Select(i => new object[] { section, i.Date.ToString("yyyy-MM-dd"), i.Description, i.Reference ?? "", i.Amount });
        var rows = new List<object[]> { new object[] { "Balance per books", "", "", "", r.BookBalance } }
            .Concat(Items("Deposits not yet credited by the bank (less)", r.DepositsNotCredited))
            .Concat(Items("Payments not yet presented (add)", r.PaymentsNotPresented))
            .Concat(Items("Bank credits not in books (add)", r.BankCreditsNotInBooks))
            .Concat(Items("Bank debits not in books (less)", r.BankDebitsNotInBooks))
            .Append(["Opening difference not yet cleared (less)", "", "", "", r.OpeningDifference])
            .Append(["Calculated balance per bank", "", "", "", r.CalculatedBankBalance])
            .Append(["Balance per bank statement", "", "", "", r.StatementBalance?.ToString() ?? "no statement"])
            .Append(["Difference", "", "", "", r.Difference?.ToString() ?? ""]);
        return await ReportExport.FileAsync(this, format, $"bank-reconciliation_{r.Code}_{r.AsOf:yyyyMMdd}", $"Bank reconciliation {r.Code} {r.Name}", $"As of {r.AsOf:dd MMM yyyy}", ["Section", "Date", "Description", "Reference", "Amount"], rows);
    }
}
