using System.Diagnostics;

namespace ClaudeUsageWidget;

/// <summary>
/// Console probe mode: fetch once with the real auth chain and print results.
/// Usage: ClaudeUsageWidget --probe
/// </summary>
internal static class Probe
{
    public static async Task<int> Run()
    {
        using var auth = new ClaudeAuthService();
        var client = new ClaudeUsageClient(auth);
        try
        {
            var snapshot = await client.GetUsageAsync();
            Console.WriteLine("=== ClaudeUsageWidget probe: SUCCESS ===");
            Console.WriteLine($"Subscription:      {auth.SubscriptionType}");
            Console.WriteLine($"5h block:          {snapshot.FiveHourPercent:F1}%  (resets {snapshot.FiveHourResetsAt.LocalDateTime:HH:mm:ss} local)");
            Console.WriteLine($"Time until reset:  {FormatDuration(snapshot.TimeUntilFiveHourReset)}");
            Console.WriteLine($"7-day window:      {snapshot.SevenDayPercent:F1}%  (resets {snapshot.SevenDayResetsAt.LocalDateTime:yyyy-MM-dd HH:mm} local)");
            Console.WriteLine();
            Console.WriteLine("Raw response:");
            Console.WriteLine(snapshot.RawJson);
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine("=== ClaudeUsageWidget probe: FAILED ===");
            for (var e = ex; e is not null; e = e.InnerException)
            {
                Console.WriteLine($"[{e.GetType().Name}] {e.Message}");
            }
            return 1;
        }
    }

    private static string FormatDuration(TimeSpan t) => t < TimeSpan.Zero
        ? "already reset"
        : $"{(int)t.TotalHours}h {t.Minutes}m {t.Seconds}s";
}
