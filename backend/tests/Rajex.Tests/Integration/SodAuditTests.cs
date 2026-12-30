using System.Net;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Services;

namespace Rajex.Tests.Integration;

[Collection("api")]
public class SodAuditTests(ApiFixture fx)
{
    [Fact]
    public void The_rules_are_told_in_plain_words_without_names_from_the_program()
    {
        // "JournalService" or "RequireJournalApproval" says nothing to the person who reads the page.
        Assert.All(SodAuditService.Rules, rule =>
            Assert.All(new[] { rule.Domain, rule.Description, rule.Mitigation }, text => Assert.DoesNotMatch("[a-z][A-Z]", text)));
    }

    [PgFact]
    public async Task Viewer_is_forbidden_and_audit_viewer_is_allowed()
    {
        var co = await fx.NewCompanyAsync();
        var (viewer, _) = await co.UserAsync("Viewer");

        var forbidden = await viewer.GetAsync($"{co.Base}/sod-audit");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.Status);

        // A role with audit.view (without users.view) must still be allowed to run the SoD audit.
        var auditorRole = await co.Admin.PostAsync($"{co.Base}/roles", new
        {
            name = "External Auditor",
            description = "Read-only audit log and SoD review",
            approvalLimit = (decimal?)null,
            permissions = new[] { Permissions.CompanyView, Permissions.AuditView },
        });
        auditorRole.EnsureOk();
        var auditorRoleId = auditorRole.Body!["id"]!.GetValue<Guid>();

        var email = $"auditor-{Guid.NewGuid():N}@test.rajex";
        (await co.Admin.PostAsync($"{co.Base}/users", new
        {
            email,
            fullName = "External Auditor User",
            initialPassword = ApiFixture.UserPassword,
            roles = new[] { new { roleId = auditorRoleId } },
        })).EnsureOk();

        var auditor = await fx.LoginAsync(email, ApiFixture.UserPassword);
        var ok = await auditor.GetAsync($"{co.Base}/sod-audit");
        ok.EnsureOk();
        Assert.Equal(15, ok.Body!["rules"]!.AsArray().Count);
    }

    [PgFact]
    public async Task Administrator_receives_all_fifteen_rules_and_summary()
    {
        var co = await fx.NewCompanyAsync();

        var res = await co.Admin.GetAsync($"{co.Base}/sod-audit");
        res.EnsureOk();

        var body = res.Body!;
        var rules = body["rules"]!.AsArray();
        Assert.Equal(15, rules.Count);
        for (var i = 1; i <= 15; i++)
        {
            var expectedCode = $"SOD-{i:D2}";
            Assert.Contains(rules, r => r!["code"]!.GetValue<string>() == expectedCode);
        }

        var summary = body["summary"]!;
        Assert.Equal(15, summary["totalRules"]!.GetValue<int>());
        Assert.True(summary["activeUsers"]!.GetValue<int>() >= 1);
        Assert.True(summary["usersWithConflicts"]!.GetValue<int>() >= 1);
        Assert.Equal(0, summary["nonAdminUsersWithConflicts"]!.GetValue<int>());

        var roleConflicts = body["roleConflicts"]!.AsArray();
        Assert.Contains(roleConflicts, c =>
            c!["roleName"]!.GetValue<string>() == "Administrator"
            && c["isSystemAdminRole"]!.GetValue<bool>());
    }

    [PgFact]
    public async Task Purchaser_alone_has_no_conflicts_and_adding_approver_surfaces_cross_role_sod05()
    {
        var co = await fx.NewCompanyAsync();
        var (_, userId) = await co.UserAsync("Purchaser");

        // Purchaser alone has zero conflicts.
        var before = await co.Admin.GetAsync($"{co.Base}/sod-audit");
        before.EnsureOk();
        var beforeForUser = before.Body!["userConflicts"]!.AsArray()
            .Where(c => c!["userId"]!.GetValue<Guid>() == userId)
            .ToList();
        Assert.Empty(beforeForUser);

        // Adding Approver to the same user immediately surfaces SOD-05 as a cross-role conflict.
        var setRes = await co.Admin.PutAsync($"{co.Base}/users/{userId}/roles", new
        {
            roles = new[]
            {
                new { roleId = co.Roles["Purchaser"], branchId = (Guid?)null },
                new { roleId = co.Roles["Approver"], branchId = (Guid?)null },
            },
        });
        setRes.EnsureStatus(HttpStatusCode.NoContent);

        var after = await co.Admin.GetAsync($"{co.Base}/sod-audit");
        after.EnsureOk();
        var afterForUser = after.Body!["userConflicts"]!.AsArray()
            .Where(c => c!["userId"]!.GetValue<Guid>() == userId)
            .ToList();

        var sod05 = Assert.Single(afterForUser, c => c!["ruleCode"]!.GetValue<string>() == "SOD-05")!;
        Assert.Equal("High", sod05["severity"]!.GetValue<string>());
        Assert.Equal(Permissions.PurchaseCreate, sod05["permissionA"]!.GetValue<string>());
        Assert.Equal(Permissions.PurchaseApprove, sod05["permissionB"]!.GetValue<string>());
        Assert.True(sod05["isCrossRole"]!.GetValue<bool>());
        Assert.False(sod05["holdsAdministratorRole"]!.GetValue<bool>());
        Assert.Null(sod05["branchId"]);
        Assert.Equal("All branches", sod05["branchScope"]!.GetValue<string>());
        Assert.Contains(sod05["rolesGrantingA"]!.AsArray(), x => x!.GetValue<string>() == "Purchaser");
        Assert.Contains(sod05["rolesGrantingB"]!.AsArray(), x => x!.GetValue<string>() == "Approver");
    }

    [PgFact]
    public async Task Branch_isolated_roles_do_not_conflict_but_all_branches_assignment_flags_conflict()
    {
        var co = await fx.NewCompanyAsync();
        var br = await co.Admin.PostAsync($"{co.Base}/branches", new { code = "BLR", name = "Bengaluru" });
        br.EnsureOk();
        var blrId = br.Body!["id"]!.GetValue<Guid>();

        // Purchaser on Head Office ONLY, Approver on BLR ONLY -> no overlapping branch scope.
        var email = $"branch-sod-{Guid.NewGuid():N}@test.rajex";
        var created = await co.Admin.PostAsync($"{co.Base}/users", new
        {
            email,
            fullName = "Branch Isolated User",
            initialPassword = ApiFixture.UserPassword,
            roles = new[]
            {
                new { roleId = co.Roles["Purchaser"], branchId = (Guid?)co.HeadOffice },
                new { roleId = co.Roles["Approver"], branchId = (Guid?)blrId },
            },
        });
        created.EnsureOk();
        var userId = created.Body!["id"]!.GetValue<Guid>();

        var isolated = await co.Admin.GetAsync($"{co.Base}/sod-audit");
        isolated.EnsureOk();
        var isolatedConflicts = isolated.Body!["userConflicts"]!.AsArray()
            .Where(c => c!["userId"]!.GetValue<Guid>() == userId)
            .ToList();
        Assert.Empty(isolatedConflicts);

        // Now move Purchaser to All Branches while keeping Approver on BLR ONLY -> conflicts on BLR.
        var promote = await co.Admin.PutAsync($"{co.Base}/users/{userId}/roles", new
        {
            roles = new[]
            {
                new { roleId = co.Roles["Purchaser"], branchId = (Guid?)null },
                new { roleId = co.Roles["Approver"], branchId = (Guid?)blrId },
            },
        });
        promote.EnsureStatus(HttpStatusCode.NoContent);

        var overlapping = await co.Admin.GetAsync($"{co.Base}/sod-audit");
        overlapping.EnsureOk();
        var overlapConflicts = overlapping.Body!["userConflicts"]!.AsArray()
            .Where(c => c!["userId"]!.GetValue<Guid>() == userId)
            .ToList();

        var sod05 = Assert.Single(overlapConflicts, c => c!["ruleCode"]!.GetValue<string>() == "SOD-05")!;
        Assert.Equal(blrId, sod05["branchId"]!.GetValue<Guid>());
        Assert.Contains("BLR", sod05["branchScope"]!.GetValue<string>());
        Assert.True(sod05["isCrossRole"]!.GetValue<bool>());
    }

    [PgFact]
    public async Task Custom_role_combining_supplier_bank_and_payment_approval_flags_sod03_on_role_and_user()
    {
        var co = await fx.NewCompanyAsync();
        var customRoleRes = await co.Admin.PostAsync($"{co.Base}/roles", new
        {
            name = "Treasury Superuser",
            description = "Manages supplier banks and approves payments",
            approvalLimit = (decimal?)null,
            permissions = new[] { Permissions.CompanyView, Permissions.SuppliersBank, Permissions.PaymentsApprove },
        });
        customRoleRes.EnsureOk();
        var roleId = customRoleRes.Body!["id"]!.GetValue<Guid>();

        var email = $"treasury-{Guid.NewGuid():N}@test.rajex";
        var userRes = await co.Admin.PostAsync($"{co.Base}/users", new
        {
            email,
            fullName = "Treasury Operator",
            initialPassword = ApiFixture.UserPassword,
            roles = new[] { new { roleId, branchId = (Guid?)null } },
        });
        userRes.EnsureOk();
        var userId = userRes.Body!["id"]!.GetValue<Guid>();

        var res = await co.Admin.GetAsync($"{co.Base}/sod-audit");
        res.EnsureOk();

        var roleConflict = Assert.Single(res.Body!["roleConflicts"]!.AsArray(), c =>
            c!["roleId"]!.GetValue<Guid>() == roleId && c["ruleCode"]!.GetValue<string>() == "SOD-03")!;
        Assert.Equal("High", roleConflict["severity"]!.GetValue<string>());
        Assert.False(roleConflict["isSystem"]!.GetValue<bool>());
        Assert.False(roleConflict["isSystemAdminRole"]!.GetValue<bool>());

        var userConflict = Assert.Single(res.Body!["userConflicts"]!.AsArray(), c =>
            c!["userId"]!.GetValue<Guid>() == userId && c["ruleCode"]!.GetValue<string>() == "SOD-03")!;
        Assert.Equal("High", userConflict["severity"]!.GetValue<string>());
        Assert.False(userConflict["isCrossRole"]!.GetValue<bool>());
        Assert.False(userConflict["holdsAdministratorRole"]!.GetValue<bool>());
        Assert.Contains(userConflict["rolesGrantingA"]!.AsArray(), x => x!.GetValue<string>() == "Treasury Superuser");
        Assert.Contains(userConflict["rolesGrantingB"]!.AsArray(), x => x!.GetValue<string>() == "Treasury Superuser");
    }

    [PgFact]
    public async Task IncludeAdministrator_false_excludes_pure_administrator_and_retains_operational_conflicts()
    {
        var co = await fx.NewCompanyAsync();
        var (_, opUserId) = await co.UserAsync("Purchaser", "Approver");

        var withAdmin = await co.Admin.GetAsync($"{co.Base}/sod-audit?includeAdministrator=true");
        withAdmin.EnsureOk();
        Assert.Contains(withAdmin.Body!["roleConflicts"]!.AsArray(), c => c!["isSystemAdminRole"]!.GetValue<bool>());
        Assert.Contains(withAdmin.Body!["userConflicts"]!.AsArray(), c => c!["holdsAdministratorRole"]!.GetValue<bool>());

        var withoutAdmin = await co.Admin.GetAsync($"{co.Base}/sod-audit?includeAdministrator=false");
        withoutAdmin.EnsureOk();

        var roleConflicts = withoutAdmin.Body!["roleConflicts"]!.AsArray();
        var userConflicts = withoutAdmin.Body!["userConflicts"]!.AsArray();
        var summary = withoutAdmin.Body!["summary"]!;

        Assert.False(withoutAdmin.Body!["includeAdministrator"]!.GetValue<bool>());
        Assert.DoesNotContain(roleConflicts, c => c!["isSystemAdminRole"]!.GetValue<bool>());
        Assert.DoesNotContain(userConflicts, c => c!["holdsAdministratorRole"]!.GetValue<bool>());

        var opConflict = Assert.Single(userConflicts, c =>
            c!["userId"]!.GetValue<Guid>() == opUserId && c["ruleCode"]!.GetValue<string>() == "SOD-05")!;
        Assert.True(opConflict["isCrossRole"]!.GetValue<bool>());
        Assert.Equal(1, summary["usersWithConflicts"]!.GetValue<int>());
        Assert.Equal(1, summary["nonAdminUsersWithConflicts"]!.GetValue<int>());
    }

    [PgFact]
    public async Task Csv_export_returns_text_csv_with_headers_and_conflicts()
    {
        var co = await fx.NewCompanyAsync();
        await co.UserAsync("Purchaser", "Approver");

        var res = await co.Admin.GetAsync($"{co.Base}/sod-audit?format=csv");
        res.EnsureOk();
        Assert.Equal("text/csv", res.Raw.Content.Headers.ContentType?.MediaType);

        var csv = await res.Raw.Content.ReadAsStringAsync();
        Assert.Contains("Scope,Subject,Email,Branch Scope,Rule Code", csv);
        Assert.Contains("SOD-05", csv);
        Assert.Contains("purchase.create", csv);
        Assert.Contains("purchase.approve", csv);
    }

    [PgFact]
    public async Task Inventory_approve_only_role_respects_its_own_approval_limit_on_stock_adjustments()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var company = (await co.Admin.GetAsync(co.Base)).Body!;
        (await co.Admin.PutAsync(co.Base, new
        {
            name = company["name"]!.GetValue<string>(),
            stateCode = "33",
            requireJournalApproval = false,
            inventoryValuationMethod = "WeightedAverage",
            requireStockAdjustmentApproval = true,
        })).EnsureOk();

        var mainWh = (await co.Admin.GetAsync($"{co.Base}/warehouses")).Body!.AsArray().Single(w => w!["code"]!.GetValue<string>() == "MAIN")!["id"]!.GetValue<Guid>();
        var nosUnit = (await co.Admin.GetAsync($"{co.Base}/units")).Body!.AsArray().Single(u => u!["code"]!.GetValue<string>() == "NOS")!["id"]!.GetValue<Guid>();
        var (store, _) = await co.UserAsync("Storekeeper");

        var itemRes = await store.PostAsync($"{co.Base}/items", new
        {
            code = "BOLT-SOD", name = "Bolt", unitId = nosUnit, type = "Stock", hsnCode = "7318", gstRate = 18m,
            salesRate = 100m, incomeAccountId = co.Accounts["4100"],
        });
        itemRes.EnsureStatus(HttpStatusCode.Created);
        var itemId = itemRes.Body!["id"]!.GetValue<Guid>();

        // Custom role holding ONLY inventory.approve (no journal/purchase/payment/sales approve) with limit 1,000.
        var roleRes = await co.Admin.PostAsync($"{co.Base}/roles", new
        {
            name = "Warehouse Supervisor",
            description = "Approves stock adjustments up to 1,000",
            approvalLimit = 1000m,
            permissions = new[] { "company.view", "inventory.view", "inventory.approve" },
        });
        roleRes.EnsureOk();
        co.Roles["Warehouse Supervisor"] = roleRes.Body!["id"]!.GetValue<Guid>();
        var (supervisor, _) = await co.UserAsync("Warehouse Supervisor");

        // Within limit (500 <= 1,000) -> succeeds.
        var okDraft = await store.PostAsync($"{co.Base}/stock-adjustments", new
        {
            warehouseId = mainWh, kind = "Opening", adjustmentDate = "2026-04-10", reason = "Within limit",
            lines = new[] { new { itemId, quantity = 5m, unitCost = 100m } },
        });
        okDraft.EnsureStatus(HttpStatusCode.Created);
        var okId = okDraft.Body!["id"]!.GetValue<Guid>();
        (await store.PostAsync($"{co.Base}/stock-adjustments/{okId}/submit")).EnsureOk();
        var okApprove = await supervisor.PostAsync($"{co.Base}/stock-adjustments/{okId}/approve");
        okApprove.EnsureOk();
        Assert.Equal("Posted", okApprove.Body!["status"]!.GetValue<string>());

        // Over limit (2,000 > 1,000) -> 403 Forbidden.
        var highDraft = await store.PostAsync($"{co.Base}/stock-adjustments", new
        {
            warehouseId = mainWh, kind = "Receipt", adjustmentDate = "2026-04-11", reason = "Over limit",
            lines = new[] { new { itemId, quantity = 20m, unitCost = 100m } },
        });
        highDraft.EnsureStatus(HttpStatusCode.Created);
        var highId = highDraft.Body!["id"]!.GetValue<Guid>();
        (await store.PostAsync($"{co.Base}/stock-adjustments/{highId}/submit")).EnsureOk();
        var blocked = await supervisor.PostAsync($"{co.Base}/stock-adjustments/{highId}/approve");
        Assert.Equal(HttpStatusCode.Forbidden, blocked.Status);
    }
}
