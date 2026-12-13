using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Purchasing;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services;

public record CurrencyInput([Required, MaxLength(10)] string Code, [Required, MaxLength(80)] string Name, [Required, MaxLength(10)] string Symbol,
    [Range(0, 4)] int DecimalPlaces = 2, bool IsActive = true);
public record CurrencyView(Guid Id, string Code, string Name, string Symbol, int DecimalPlaces, bool IsActive, decimal? LatestRate, DateOnly? LatestRateDate);

public record ExchangeRateInput([Required, MaxLength(10)] string CurrencyCode, DateOnly EffectiveDate, [Range(0.000001, 999999999)] decimal RateToBase,
    [MaxLength(300)] string? Notes = null);
public record ExchangeRateView(Guid Id, string CurrencyCode, DateOnly EffectiveDate, decimal RateToBase, string? Notes);
public record ResolvedRateView(string CurrencyCode, string BaseCurrency, DateOnly Date, decimal RateToBase, bool IsBaseCurrency, DateOnly? RateDate);

public record ForexGainLossInput(Guid BranchId, DateOnly EntryDate, [Required, MaxLength(10)] string CurrencyCode,
    decimal ForeignAmount, decimal OriginalRate, decimal SettlementRate, Guid CounterAccountId,
    PartyType? PartyType, Guid? PartyId, [MaxLength(100)] string? Reference, [MaxLength(500)] string? Notes);
public record ForexGainLossResult(Guid JournalId, string JournalNumber, decimal GainLossAmount, string Kind);

/// <summary>SAP-style multi-currency master, dated exchange rates, conversion and realized forex gain/loss posting.</summary>
public class MultiCurrencyService(RajexDbContext db, PurchasingSupport support, JournalService journals, AuditWriter audit)
{
    public async Task<List<CurrencyView>> ListCurrenciesAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyView);
        var list = await db.CompanyCurrencies.AsNoTracking().Where(c => c.CompanyId == actor.CompanyId).OrderBy(c => c.Code).ToListAsync(ct);
        var rates = await db.ExchangeRates.AsNoTracking().Where(r => r.CompanyId == actor.CompanyId)
            .OrderByDescending(r => r.EffectiveDate).ToListAsync(ct);
        var latest = rates.GroupBy(r => r.CurrencyCode).ToDictionary(g => g.Key, g => g.First());
        return list.Select(c =>
        {
            latest.TryGetValue(c.Code, out var r);
            return new CurrencyView(c.Id, c.Code, c.Name, c.Symbol, c.DecimalPlaces, c.IsActive, r?.RateToBase, r?.EffectiveDate);
        }).ToList();
    }

    public async Task<CurrencyView> SaveCurrencyAsync(Actor actor, Guid? id, CurrencyInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyManage);
        var code = input.Code.Trim().ToUpperInvariant();
        if (code.Length is < 2 or > 10 || !code.All(char.IsLetter))
            throw new BusinessRuleException("currency.code", "Currency code must be 2–10 letters (e.g. USD, EUR).");
        var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == actor.CompanyId, ct);
        if (string.Equals(code, company.BaseCurrency, StringComparison.OrdinalIgnoreCase))
            throw new BusinessRuleException("currency.base", $"{code} is already the company's base currency.");
        if (await db.CompanyCurrencies.AnyAsync(c => c.CompanyId == actor.CompanyId && c.Code == code && c.Id != id, ct))
            throw new BusinessRuleException("currency.duplicate", $"Currency {code} already exists.");

        CompanyCurrency cur;
        if (id is null)
        {
            cur = new CompanyCurrency { CompanyId = actor.CompanyId };
            db.CompanyCurrencies.Add(cur);
        }
        else
        {
            cur = await db.CompanyCurrencies.FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == actor.CompanyId, ct)
                ?? throw new NotFoundException("Currency not found.");
        }
        cur.Code = code;
        cur.Name = input.Name.Trim();
        cur.Symbol = input.Symbol.Trim();
        cur.DecimalPlaces = input.DecimalPlaces;
        cur.IsActive = input.IsActive;
        audit.Add(actor.CompanyId, id is null ? "currency.created" : "currency.updated", nameof(CompanyCurrency), cur.Id, new { cur.Code, cur.IsActive });
        await db.SaveChangesAsync(ct);
        var latest = await db.ExchangeRates.AsNoTracking().Where(r => r.CompanyId == actor.CompanyId && r.CurrencyCode == code)
            .OrderByDescending(r => r.EffectiveDate).FirstOrDefaultAsync(ct);
        return new(cur.Id, cur.Code, cur.Name, cur.Symbol, cur.DecimalPlaces, cur.IsActive, latest?.RateToBase, latest?.EffectiveDate);
    }

    public async Task<List<ExchangeRateView>> ListRatesAsync(Actor actor, string? currencyCode, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyView);
        var q = db.ExchangeRates.AsNoTracking().Where(r => r.CompanyId == actor.CompanyId);
        if (!string.IsNullOrWhiteSpace(currencyCode))
        {
            var code = currencyCode.Trim().ToUpperInvariant();
            q = q.Where(r => r.CurrencyCode == code);
        }
        return await q.OrderByDescending(r => r.EffectiveDate).ThenBy(r => r.CurrencyCode).Take(200)
            .Select(r => new ExchangeRateView(r.Id, r.CurrencyCode, r.EffectiveDate, r.RateToBase, r.Notes)).ToListAsync(ct);
    }

    public async Task<ExchangeRateView> SaveRateAsync(Actor actor, ExchangeRateInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyManage);
        var code = input.CurrencyCode.Trim().ToUpperInvariant();
        if (!await db.CompanyCurrencies.AnyAsync(c => c.CompanyId == actor.CompanyId && c.Code == code && c.IsActive, ct))
            throw new BusinessRuleException("currency.not_found", $"Active currency '{code}' not found. Add it first.");
        if (input.RateToBase <= 0) throw new BusinessRuleException("exchange_rate.value", "Exchange rate must be positive.");

        var rate = await db.ExchangeRates.FirstOrDefaultAsync(r => r.CompanyId == actor.CompanyId && r.CurrencyCode == code && r.EffectiveDate == input.EffectiveDate, ct);
        if (rate is null)
        {
            rate = new ExchangeRate { CompanyId = actor.CompanyId, CurrencyCode = code, EffectiveDate = input.EffectiveDate };
            db.ExchangeRates.Add(rate);
        }
        rate.RateToBase = input.RateToBase;
        rate.Notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim();
        audit.Add(actor.CompanyId, "exchange_rate.saved", nameof(ExchangeRate), rate.Id, new { rate.CurrencyCode, rate.EffectiveDate, rate.RateToBase });
        await db.SaveChangesAsync(ct);
        return new(rate.Id, rate.CurrencyCode, rate.EffectiveDate, rate.RateToBase, rate.Notes);
    }

    public async Task<ResolvedRateView> ResolveRateAsync(Actor actor, string? currencyCode, DateOnly date, CancellationToken ct = default)
    {
        var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == actor.CompanyId, ct);
        var code = string.IsNullOrWhiteSpace(currencyCode) ? company.BaseCurrency : currencyCode.Trim().ToUpperInvariant();
        if (string.Equals(code, company.BaseCurrency, StringComparison.OrdinalIgnoreCase))
            return new(company.BaseCurrency, company.BaseCurrency, date, 1m, true, null);

        var rate = await db.ExchangeRates.AsNoTracking()
            .Where(r => r.CompanyId == actor.CompanyId && r.CurrencyCode == code && r.EffectiveDate <= date)
            .OrderByDescending(r => r.EffectiveDate).FirstOrDefaultAsync(ct)
            ?? throw new BusinessRuleException("exchange_rate.missing", $"No exchange rate found for {code} on or before {date:yyyy-MM-dd}.");
        return new(code, company.BaseCurrency, date, rate.RateToBase, false, rate.EffectiveDate);
    }

    /// <summary>Posts realized forex gain or loss on foreign-currency settlement against 4310 Foreign Exchange Gain / Loss.</summary>
    public async Task<ForexGainLossResult> PostForexGainLossAsync(Actor actor, ForexGainLossInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.JournalPost);
        await support.BranchAsync(actor, input.BranchId, ct);
        if (input.ForeignAmount <= 0) throw new BusinessRuleException("forex.amount", "Foreign amount must be positive.");
        if (input.OriginalRate <= 0 || input.SettlementRate <= 0) throw new BusinessRuleException("forex.rate", "Rates must be positive.");

        var diff = Math.Round(input.ForeignAmount * (input.SettlementRate - input.OriginalRate), 2, MidpointRounding.AwayFromZero);
        if (diff == 0m) throw new BusinessRuleException("forex.zero", "Settlement rate equals original rate; no forex gain or loss to post.");

        var counter = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == input.CounterAccountId && a.CompanyId == actor.CompanyId && !a.IsGroup && a.IsActive, ct)
            ?? throw new BusinessRuleException("forex.account", "Counter account not found or inactive.");
        var fxAccount = await support.SystemAccountAsync(actor.CompanyId, AccountSubtype.ForexGainLoss, ct);
        var code = input.CurrencyCode.Trim().ToUpperInvariant();
        var abs = Math.Abs(diff);
        var isGain = diff > 0;
        var desc = $"Realized forex {(isGain ? "gain" : "loss")} on {input.ForeignAmount:0.##} {code} ({input.OriginalRate:0.####} -> {input.SettlementRate:0.####})";

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var lines = isGain
            ? new List<JournalLineInput>
            {
                new(counter.Id, abs, 0, desc, null, input.PartyType, input.PartyId),
                new(fxAccount, 0, abs, desc),
            }
            : new List<JournalLineInput>
            {
                new(fxAccount, abs, 0, desc),
                new(counter.Id, 0, abs, desc, null, input.PartyType, input.PartyId),
            };

        var j = await journals.PostSystemJournalAsync(actor, input.BranchId, input.EntryDate,
            string.IsNullOrWhiteSpace(input.Notes) ? desc : $"{desc} — {input.Notes.Trim()}",
            input.Reference, "ForexGainLoss", Guid.NewGuid(), lines, ct);
        audit.Add(actor.CompanyId, "forex.posted", "Journal", j.Id, new { code, input.ForeignAmount, input.OriginalRate, input.SettlementRate, diff });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(j.Id, j.Number ?? "", diff, isGain ? "Gain" : "Loss");
    }
}
