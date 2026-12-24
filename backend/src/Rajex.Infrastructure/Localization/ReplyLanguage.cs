namespace Rajex.Infrastructure.Localization;

/// <summary>
/// The language one request is answered in, seen by everything that runs for it. English outside a request (background work, tests).
/// </summary>
public sealed class ReplyLanguage
{
    private static readonly AsyncLocal<ReplyLanguage?> Request = new();
    private static readonly ReplyLanguage None = new(ServerText.English, false);

    private ReplyLanguage(string code, bool companyDecides) { Code = code; CompanyDecides = companyDecides; }

    public string Code { get; private set; }
    /// <summary>The reader has not chosen a language: the company's default applies once the request is known to be for one of their companies.</summary>
    public bool CompanyDecides { get; }

    public static ReplyLanguage Current => Request.Value ?? None;
    /// <summary>Starts a request. <paramref name="code"/> null: the reader leaves it to the company.</summary>
    public static void Begin(string? code) => Request.Value = new ReplyLanguage(code ?? ServerText.English, code is null);
    public void UseCompanyDefault(string code) { if (CompanyDecides) Code = code; }
}
