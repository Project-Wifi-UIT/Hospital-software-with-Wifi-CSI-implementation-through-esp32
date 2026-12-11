using HospitalUsers.Models;
using HospitalUsers.Services;

namespace HospitalUsers.Diagnostics;

internal static class PreviewLogChecks
{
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
    }
}
