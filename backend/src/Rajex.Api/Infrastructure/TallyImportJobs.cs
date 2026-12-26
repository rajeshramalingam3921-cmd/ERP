using System.Collections.Concurrent;
using Rajex.Domain.Common;
using Rajex.Infrastructure.Localization;
using Rajex.Infrastructure.Services;
using Rajex.Infrastructure.Services.Tally;

namespace Rajex.Api.Infrastructure;

/// <summary>State: None, Running, Done or Failed. A failed import has entered nothing.</summary>
public sealed record TallyImportStatus(string State, int Entered = 0, int Total = 0, TallyBackupResult? Result = null, [property: ServerText] string? Error = null);

/// <summary>
/// Runs the import of a Tally backup after the upload was answered: a year of vouchers takes longer than a request may. The state is kept in memory only. The import
/// is one transaction, so a restart of the server in the middle of it leaves nothing behind and it is simply started again.
/// </summary>
public sealed class TallyImportJobs(IServiceScopeFactory scopes, IHttpContextAccessor accessor, IHostApplicationLifetime lifetime, ILogger<TallyImportJobs> log)
{
    private readonly ConcurrentDictionary<Guid, TallyImportStatus> states = new();

    public TallyImportStatus Status(Actor actor)
    {
        TallyBackupService.Authorize(actor);
        return states.GetValueOrDefault(actor.CompanyId) ?? new("None");
    }

    public TallyImportStatus Start(Actor actor, HttpContext request, ReadOnlyMemory<byte> file)
    {
        TallyBackupService.Authorize(actor);
        var running = new TallyImportStatus("Running");
        lock (states)
        {
            if (states.TryGetValue(actor.CompanyId, out var now) && now.State == "Running")
                throw new ConflictException("tally_backup.running", "A Tally backup is already being imported into this company.");
            states[actor.CompanyId] = running;
        }
        // The audit log names the user, address and request that started the import, which are gone when the request ends.
        var context = new DefaultHttpContext { User = request.User };
        context.Connection.RemoteIpAddress = request.Connection.RemoteIpAddress;
        // An own reference per import, since a client may send the same one with every request: undoing the import finds what it created by it.
        context.Items[HttpContextExtensions.CorrelationKey] = $"{request.Items[HttpContextExtensions.CorrelationKey]}.{Guid.NewGuid():N}";
        // Without the flow of the request's context: setting the accessor below would otherwise take the context away from the request itself.
        using (ExecutionContext.SuppressFlow()) _ = Task.Run(() => RunAsync(actor, context, file));
        return running;
    }

    /// <summary>Before the import into the company is undone, and after it.</summary>
    public void Forget(Guid companyId)
    {
        lock (states)
        {
            if (states.TryGetValue(companyId, out var now) && now.State == "Running")
                throw new ConflictException("tally_backup.running", "A Tally backup is already being imported into this company.");
            states.TryRemove(companyId, out _);
        }
    }

    private async Task RunAsync(Actor actor, HttpContext context, ReadOnlyMemory<byte> file)
    {
        accessor.HttpContext = context;
        TallyImportStatus end;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var result = await scope.ServiceProvider.GetRequiredService<TallyBackupService>().ImportAsync(actor, file,
                (entered, total) => states[actor.CompanyId] = new("Running", entered, total), lifetime.ApplicationStopping);
            end = new("Done", Result: result);
        }
        catch (Exception ex) when (ex is BusinessRuleException or ConflictException or NotFoundException or ForbiddenException)
        {
            end = new("Failed", Error: ex.Message);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Import of a Tally backup into company {CompanyId} failed", actor.CompanyId);
            end = new("Failed", Error: "The import stopped because of an unexpected error. Nothing was imported.");
        }
        states[actor.CompanyId] = end;
        TallyBackupService.GiveBackMemory();
    }
}
