using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;

namespace JuiceBar.Tests;

public class SeedTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Running_the_daily_seed_again_adds_missing_slots_and_never_brings_back_a_removed_menu()
    {
        var empty = new JsonObject { ["items"] = new JsonArray(), ["extras"] = new JsonArray(), ["punchCardSize"] = 7 };
        (await api.Client.PutAsJsonAsync("/api/admin/menu", empty)).EnsureSuccessStatusCode();
        await using var db = await api.Db();
        var slots = await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM pickup_slots");
        await db.ExecuteAsync("DELETE FROM pickup_slots ORDER BY starts_at DESC LIMIT 10");

        await api.RunScript("seed.sql");

        var menu = await api.Client.GetFromJsonAsync<JsonElement>("/api/admin/menu");
        Assert.Equal(0, menu.GetProperty("items").GetArrayLength());
        Assert.Equal(0, menu.GetProperty("extras").GetArrayLength());
        Assert.Equal(7, menu.GetProperty("punchCardSize").GetInt32());
        Assert.Equal(slots, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM pickup_slots"));
    }
}
