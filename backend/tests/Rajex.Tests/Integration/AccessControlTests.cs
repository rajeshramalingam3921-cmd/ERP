using System.Net;

namespace Rajex.Tests.Integration;

[Collection("api")]
public class AccessControlTests(ApiFixture fx)
{
    [PgFact]
    public async Task Users_cannot_see_other_companies()
    {
        var a = await fx.NewCompanyAsync();
        var b = await fx.NewCompanyAsync();
        var (userA, _) = await a.UserAsync("Administrator");

        Assert.Equal(HttpStatusCode.OK, (await userA.GetAsync($"{a.Base}/accounts")).Status);
        foreach (var path in new[] { "", "/accounts", "/journals", "/users", "/reports/trial-balance?from=2026-04-01&to=2027-03-31" })
            Assert.Equal(HttpStatusCode.NotFound, (await userA.GetAsync($"{b.Base}{path}")).Status);
    }

    [PgFact]
    public async Task Journal_cannot_reference_another_companys_accounts()
    {
        var a = await fx.NewCompanyAsync();
        var b = await fx.NewCompanyAsync();
        var body = new
        {
            branchId = a.HeadOffice, journalDate = "2026-06-01", narration = "cross", type = "Manual",
            lines = new[] { new { accountId = a.Accounts["1110"], debit = 10m, credit = 0m }, new { accountId = b.Accounts["3100"], debit = 0m, credit = 10m } },
        };
        var r = await a.Admin.PostAsync($"{a.Base}/journals", body);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.Status);
        Assert.Equal("journal.account", r.Code);
    }

    [PgFact]
    public async Task Journal_cannot_use_another_companys_branch()
    {
        var a = await fx.NewCompanyAsync();
        var b = await fx.NewCompanyAsync();
        var body = new
        {
            branchId = b.HeadOffice, journalDate = "2026-06-01", narration = "cross", type = "Manual",
            lines = new[] { new { accountId = a.Accounts["1110"], debit = 10m, credit = 0m }, new { accountId = a.Accounts["3100"], debit = 0m, credit = 10m } },
        };
        var r = await a.Admin.PostAsync($"{a.Base}/journals", body);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.Status);
    }

    [PgFact]
    public async Task Viewer_cannot_create_journals_or_manage_users()
    {
        var co = await fx.NewCompanyAsync();
        var (viewer, _) = await co.UserAsync("Viewer");
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync($"{co.Base}/journals")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await co.CreateAsync(viewer, "2026-06-01", [new("1110", 5, 0), new("3100", 0, 5)])).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync($"{co.Base}/users")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{co.Base}/accounts", new { code = "9999", name = "x", type = "Asset", subtype = "None", isGroup = false })).Status);
    }

    [PgFact]
    public async Task Removed_user_loses_access_immediately()
    {
        var co = await fx.NewCompanyAsync();
        var (acct, uid) = await co.UserAsync("Accountant");
        Assert.Equal(HttpStatusCode.OK, (await acct.GetAsync($"{co.Base}/journals")).Status);
        var email = (await acct.GetAsync("/api/v1/auth/me")).Body!["user"]!["email"]!.GetValue<string>();
        Assert.Equal(HttpStatusCode.NoContent, (await co.Admin.DeleteAsync($"{co.Base}/users/{uid}")).Status);
        // Removal ends the user's sessions, so the access token already held stops working at once...
        Assert.Equal(HttpStatusCode.Unauthorized, (await acct.GetAsync($"{co.Base}/journals")).Status);
        // ...and a new sign-in no longer reaches the company.
        var again = await fx.LoginAsync(email, ApiFixture.UserPassword);
        Assert.Equal(HttpStatusCode.NotFound, (await again.GetAsync($"{co.Base}/journals")).Status);
    }

    [PgFact]
    public async Task Last_administrator_cannot_be_removed()
    {
        var co = await fx.NewCompanyAsync();
        var me = (await co.Admin.GetAsync("/api/v1/auth/me")).Body!["user"]!["id"]!.GetValue<Guid>();
        var r = await co.Admin.PutAsync($"{co.Base}/users/{me}/roles", new { roles = new[] { new { roleId = co.Roles["Viewer"] } } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.Status);
        Assert.Equal("user.last_admin", r.Code);
    }

    [PgFact]
    public async Task Branch_scoped_user_cannot_post_to_other_branch()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var br = await co.Admin.PostAsync($"{co.Base}/branches", new { code = "BLR", name = "Bengaluru" });
        br.EnsureOk();
        var blr = br.Body!["id"]!.GetValue<Guid>();
        var email = $"b{Guid.NewGuid():N}@test.rajex";
        (await co.Admin.PostAsync($"{co.Base}/users", new { email, fullName = "Branch user", initialPassword = ApiFixture.UserPassword,
            roles = new[] { new { roleId = co.Roles["Accountant"], branchId = (Guid?)blr } } })).EnsureOk();
        var user = await fx.LoginAsync(email, ApiFixture.UserPassword);
        var r = await user.PostAsync($"{co.Base}/journals", co.JournalBody("2026-06-01", new("1110", 5, 0), new("3100", 0, 5))); // head office
        Assert.Equal(HttpStatusCode.Forbidden, r.Status);
        var branches = (await user.GetAsync($"{co.Base}/branches")).Body!.AsArray();
        Assert.Single(branches);
    }
}
