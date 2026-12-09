namespace Rajex.Infrastructure.Services.Banking;

public record BankFeedLine(DateOnly Date, string Description, string? Reference, decimal Amount, decimal? Balance);
public record BankFeed(DateOnly From, DateOnly To, decimal OpeningBalance, decimal ClosingBalance, IReadOnlyList<BankFeedLine> Lines);
public record PaymentInstruction(Guid PaymentId, string DebitAccountReference, string BeneficiaryName, string BeneficiaryAccount, string BeneficiaryIfsc,
    decimal Amount, string Narration);
public record PaymentInstructionResult(string ProviderReference, string Status);

public class BankingProviderException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>
/// An authorised banking connection (the bank's corporate API or a licensed aggregator) for statement feeds and payment
/// instructions. Credentials come from configuration, never from source control.
/// </summary>
public interface IBankingProvider
{
    string Name { get; }
    bool IsConfigured { get; }
    Task<BankFeed> FetchStatementAsync(string accountReference, DateOnly from, DateOnly to, CancellationToken ct);
    Task<PaymentInstructionResult> InitiatePaymentAsync(PaymentInstruction instruction, CancellationToken ct);
}

/// <summary>The default: no banking connection. Every call is refused; no statement or payment status is ever invented.</summary>
public sealed class UnconfiguredBankingProvider : IBankingProvider
{
    public const string NotConfiguredCode = "banking.not_configured";
    public const string Message = "No banking connection is configured for this installation. Import the statement file downloaded from the bank, " +
                                  "and make payments in the bank's own channel.";
    public string Name => "none";
    public bool IsConfigured => false;
    public Task<BankFeed> FetchStatementAsync(string accountReference, DateOnly from, DateOnly to, CancellationToken ct) =>
        throw new BankingProviderException(NotConfiguredCode, Message);
    public Task<PaymentInstructionResult> InitiatePaymentAsync(PaymentInstruction instruction, CancellationToken ct) =>
        throw new BankingProviderException(NotConfiguredCode, Message);
}
