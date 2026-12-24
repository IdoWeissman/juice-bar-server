using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace JuiceBar.Tests;

/// <summary>Pickup slots as seeded (08:00 to 19:50, today and tomorrow), seen at chosen times of day.</summary>
public class SlotTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    private async Task<DateTime> SeededDay()
    {
        await using var db = await api.Db();
        return await db.ExecuteScalarAsync<DateTime>("SELECT DATE(MIN(starts_at)) FROM pickup_slots");
    }

    private static List<JsonElement> SlotsIn(JsonElement response) => response.GetProperty("slots").EnumerateArray().ToList();

    [Fact]
    public async Task Slots_that_have_started_are_hidden_and_rejected()
    {
        var noon = (await SeededDay()).AddHours(12);
        var client = api.ClientAt(noon);

        var response = await client.GetFromJsonAsync<JsonElement>("/api/slots");
        Assert.Equal("Ramat Gan", response.GetProperty("branch").GetString());
        Assert.True(response.GetProperty("isToday").GetBoolean());
        Assert.Equal("12:10", SlotsIn(response)[0].GetProperty("time").GetString());

        await using var db = await api.Db();
        var started = await db.ExecuteScalarAsync<int>("SELECT id FROM pickup_slots WHERE starts_at = @noon", new { noon });
        var order = await client.PostAsJsonAsync("/api/orders", await Order(started));
        Assert.Equal(HttpStatusCode.BadRequest, order.StatusCode);
        Assert.Contains("already passed", await order.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Slots_show_the_places_left_and_a_full_one_is_listed_with_none()
    {
        var day = await SeededDay();
        await using var db = await api.Db();
        await db.ExecuteAsync("UPDATE pickup_slots SET booked = 2 WHERE starts_at = @at", new { at = day.AddHours(15) });
        await db.ExecuteAsync("UPDATE pickup_slots SET booked = capacity WHERE starts_at = @at", new { at = day.AddHours(16) });

        var slots = SlotsIn(await api.ClientAt(day.AddHours(14)).GetFromJsonAsync<JsonElement>("/api/slots"));

        int Remaining(string time) =>
            slots.Single(s => s.GetProperty("time").GetString() == time).GetProperty("remaining").GetInt32();
        Assert.Equal(3, Remaining("15:00"));
        Assert.Equal(0, Remaining("16:00"));
    }

    [Fact]
    public async Task After_the_last_slot_of_the_day_tomorrow_is_offered_and_the_order_says_so()
    {
        var day = await SeededDay();
        var client = api.ClientAt(day.AddHours(19).AddMinutes(55));
        var tomorrow = day.AddDays(1).ToString("yyyy-MM-dd");

        var response = await client.GetFromJsonAsync<JsonElement>("/api/slots");
        Assert.False(response.GetProperty("isToday").GetBoolean());
        Assert.Equal(tomorrow, response.GetProperty("date").GetString());
        var first = SlotsIn(response)[0];
        Assert.Equal("08:00", first.GetProperty("time").GetString());

        var order = await client.PostAsJsonAsync("/api/orders", await Order(first.GetProperty("id").GetInt32()));
        Assert.Equal(HttpStatusCode.Created, order.StatusCode);
        var placed = await order.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(tomorrow, placed.GetProperty("pickupDate").GetString());
        Assert.False(placed.GetProperty("isToday").GetBoolean());
    }

    private async Task<object> Order(int slotId) => new
    {
        lines = new[] { new { menuItemId = await api.ItemId("Citrus Mint"), size = "S", quantity = 1 } },
        name = "Noa", phone = "0505550142", slotId,
    };
}
