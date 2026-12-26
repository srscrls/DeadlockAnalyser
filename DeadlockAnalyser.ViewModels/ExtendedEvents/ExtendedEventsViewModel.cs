using DeadlockAnalyser.Core.Comparison;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.ViewModels.Shared;

namespace DeadlockAnalyser.ViewModels.ExtendedEvents;

public sealed class ExtendedEventsViewModel : SqlDialogViewModel
{
    private readonly IExtendedEventsReader reader;

    public ExtendedEventsViewModel(IExtendedEventsReader reader)
    {
        this.reader = reader;
        Status = "History depends on the events still retained by SQL Server.";
    }

    public bool UseLocal { get; set; } = true;
    public string Server { get; set; } = "";
    public bool RingBuffer { get; set; }
    public string Days { get; set; } = "30";
    public string Limit { get; set; } = "100";
    public bool AutoResolve { get; set; } = true;
    public string SelectedServer { get; private set; } = "";
    public DeadlockImportResult? Result { get; private set; }

    public async Task<bool> ImportAsync()
    {
        if (!CanEdit) return false;
        Result = null;
        var server = UseLocal ? "lpc:localhost" : Server.Trim();
        if (server.Length == 0)
        {
            Status = "Enter a server.";
            return false;
        }
        if (!int.TryParse(Days, out var days) || days is < 1 or > 365 ||
            !int.TryParse(Limit, out var limit) || limit is < 1 or > 1000)
        {
            Status = "Enter 1–365 days and 1–1000 events using whole numbers.";
            return false;
        }
        var ring = RingBuffer;
        await RunAsync("Reading system_health…",
            token => Task.Run(() => reader.ReadAsync(server, ring, days, limit, token), token),
            data =>
            {
                if (data.Batch.Imported == 0)
                {
                    Status = ("No usable deadlock reports in this range. " + string.Join(" ", data.Notes)).TrimEnd();
                    return;
                }
                SelectedServer = server;
                Result = data;
                Status = $"{data.Batch.Imported} reports imported.";
            });
        return CanEdit && Result != null;
    }
}
