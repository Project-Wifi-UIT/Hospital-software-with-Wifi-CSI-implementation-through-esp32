using HospitalUsers.Models;
using HospitalUsers.Services;

namespace HospitalUsers.Diagnostics;

internal static class PreviewLogChecks
{
    internal sealed class DelayedLogService : IAdminLogService
    {
        internal TaskCompletionSource<IReadOnlyList<AdminSystemLogEntry>> FirstLoad { get; } = new();
        internal int Loads { get; private set; }

        public Task<IReadOnlyList<AdminSystemLogEntry>> GetLogsAsync(User admin, string? keyword = null,
            string? severity = null, string? status = null) =>
            ++Loads == 1 ? FirstLoad.Task : Task.FromResult<IReadOnlyList<AdminSystemLogEntry>>([]);

        public Task<AdminSystemLogEntry?> GetLogByIdAsync(User admin, string logId) =>
            Task.FromResult<AdminSystemLogEntry?>(null);

        public Task RecordActionAsync(User admin, string action, string severity, string status,
            string endpoint, string summary, string detailPayload, string executionResult,
            System.Net.IPAddress? clientAddress = null) => Task.CompletedTask;
    }

    internal static async Task Run(User admin)
    {
        IAdminLogService service = new SimulatedAdminLogService();
        const string action = "Concurrent preview action";
        const int count = 128;
        await Task.WhenAll(Enumerable.Range(0, count).Select(index => Task.Run(async () =>
        {
            string summary = $"Preview operation {index}";
            await service.RecordActionAsync(admin, action, "INFO", "SUCCESS", "/preview", summary, "{}", "Recorded");
            var snapshot = await service.GetLogsAsync(admin, action);
            var saved = snapshot.Single(entry => entry.Summary == summary);
            if (await service.GetLogByIdAsync(admin, saved.LogId) != saved)
                throw new InvalidOperationException("Preview log lookup returned a different event.");
        })));

        var recorded = await service.GetLogsAsync(admin, action);
        if (recorded.Count != count || recorded.Select(entry => entry.LogId).Distinct().Count() != count)
            throw new InvalidOperationException("Concurrent preview actions must each retain a unique log entry.");
        if (recorded.Any(entry => entry.IpAddress is not null))
            throw new InvalidOperationException("An offline preview action cannot have a client IP address.");

        var address = System.Net.IPAddress.Parse("2001:db8::42");
        await service.RecordActionAsync(admin, "Request preview", "INFO", "SUCCESS", "/preview", "", "{}", "", address);
        if ((await service.GetLogsAsync(admin, address.ToString())).Single().IpAddress != address.ToString())
            throw new InvalidOperationException("The supplied request address must be preserved and searchable.");

        var accounts = new SimulatedUserManagementService(service);
        var pending = new SimulatedPendingAdminService(accounts);
        var request = (await pending.LoadPendingAsync(admin)).Users!.First();
        if (!(await pending.DecideAsync(admin, request.UserId, "APPROVED", request.RequestedRole)).Success ||
            (await accounts.GetAllAccountsAsync(admin)).Single(account => account.UserId == request.UserId).Status != "ACTIVE" ||
            (await pending.LoadPendingAsync(admin)).Users!.Any(account => account.UserId == request.UserId))
            throw new InvalidOperationException("Approval and account management must share the same preview account.");
        if ((await pending.SuspendUserAsync(admin, admin.StaffId)).Success ||
            (await pending.UnsuspendUserAsync(admin, admin.StaffId)).Success ||
            (await pending.RevokeSessionsAsync(admin, admin.StaffId)).Success)
            throw new InvalidOperationException("Preview actions must reject self-targeting.");
        if ((await pending.SuspendUserAsync(admin, "BV-9999")).Success ||
            (await pending.UnsuspendUserAsync(admin, "BV-9999")).Success ||
            (await pending.RevokeSessionsAsync(admin, "BV-9999")).Success)
            throw new InvalidOperationException("The approval preview must not report account changes for unknown staff.");

        var otherAdmin = admin with { UserId = 2, StaffId = "TEST-02" };
        await accounts.GetAllAccountsAsync(admin);
        if ((await accounts.GetAllAccountsAsync(otherAdmin)).Any(account => account.StaffId == admin.StaffId))
            throw new InvalidOperationException("Preview sessions must not add the viewer to the shared account list.");
        if ((await accounts.DeleteAccountAsync(otherAdmin, admin.StaffId)).Success)
            throw new InvalidOperationException("A preview admin cannot delete another session's viewer.");

        string target = (await accounts.GetAllAccountsAsync(admin)).First(account => account.Status == "ACTIVE" && !account.IsAdmin).StaffId;
        var concurrentDeletes = await Task.WhenAll(Enumerable.Range(0, 24).Select(_ => Task.Run(async () =>
        {
            await accounts.GetAllAccountsAsync(admin);
            return await accounts.DeleteAccountAsync(admin, target);
        })));
        if (concurrentDeletes.Count(result => result.Success) != 1 ||
            (await accounts.GetAllAccountsAsync(admin)).Any(account => account.StaffId == target))
            throw new InvalidOperationException("Concurrent preview account actions must delete a target only once.");
    }
}
