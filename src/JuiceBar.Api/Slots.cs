using Dapper;
using MySqlConnector;

namespace JuiceBar.Api;

public sealed record SlotView(int Id, string Time, DateTime StartsAt, int Capacity, int Remaining);

public sealed record SlotsResponse(DateOnly Date, bool IsToday, IReadOnlyList<SlotView> Slots);

public static class Slots
{
    /// <summary>The slots still ahead on the next day that has any (today, or tomorrow once today is over).
    /// Slots that have started are hidden.</summary>
    public static async Task<SlotsResponse> Upcoming(MySqlDataSource dataSource, Branch branch)
    {
        var now = branch.Now;
        await using var db = await dataSource.OpenConnectionAsync();
        var rows = (await db.QueryAsync<(int Id, DateTime StartsAt, int Capacity, int Booked)>("""
            SELECT id, starts_at, capacity, booked FROM pickup_slots
            WHERE starts_at > @now
              AND DATE(starts_at) = (SELECT MIN(DATE(starts_at)) FROM pickup_slots WHERE starts_at > @now)
            ORDER BY starts_at
            """, new { now })).ToList();

        var date = rows.Count > 0 ? DateOnly.FromDateTime(rows[0].StartsAt) : DateOnly.FromDateTime(now);
        return new SlotsResponse(date, date == DateOnly.FromDateTime(now),
            rows.Select(r => new SlotView(r.Id, r.StartsAt.ToString("HH:mm"), r.StartsAt, r.Capacity, r.Capacity - r.Booked))
                .ToList());
    }
}
