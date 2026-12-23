using AeroFlow.Data;

namespace AeroFlow.Services
{
    /// <summary>
    /// Background worker: every few minutes it (1) expires blocked bookings and releases their seats,
    /// (2) sends due 21-day reminders, and once per day (3) extends the schedule horizon.
    /// </summary>
    public class MaintenanceHostedService : BackgroundService
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly ILogger<MaintenanceHostedService> _log;
        private DateTime _lastHorizon = DateTime.MinValue;
        public MaintenanceHostedService(IServiceScopeFactory scopes, ILogger<MaintenanceHostedService> log) { _scopes = scopes; _log = log; }

        protected override async Task ExecuteAsync(CancellationToken stop)
        {
            await Task.Delay(TimeSpan.FromSeconds(20), stop);   // let startup seeding finish first
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    using var scope = _scopes.CreateScope();
                    var sp = scope.ServiceProvider;
                    int expired = await sp.GetRequiredService<IBookingService>().ExpireDueBlocksAsync(stop);
                    int reminders = await sp.GetRequiredService<IReminderService>().ProcessDueAsync(stop);
                    if (DateTime.UtcNow - _lastHorizon > TimeSpan.FromHours(24))
                    { await sp.GetRequiredService<IScheduleGenerator>().EnsureHorizonAsync(stop); _lastHorizon = DateTime.UtcNow; }
                    if (expired + reminders > 0) _log.LogInformation("Maintenance: {Expired} blocks expired, {Reminders} reminders sent", expired, reminders);
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex) { _log.LogError(ex, "Maintenance cycle failed"); }
                await Task.Delay(TimeSpan.FromMinutes(5), stop);
            }
        }
    }
}
