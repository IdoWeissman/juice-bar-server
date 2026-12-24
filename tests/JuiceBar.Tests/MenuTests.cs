using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;

namespace JuiceBar.Tests;

public class MenuTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    private async Task<JsonObject> AdminMenu() =>
        (await api.Client.GetFromJsonAsync<JsonObject>("/api/admin/menu"))!;

    private static JsonObject Item(JsonObject menu, string name) =>
        menu["items"]!.AsArray().Select(i => i!.AsObject()).Single(i => (string)i["name"]! == name);

    private Task<HttpResponseMessage> Save(JsonObject menu) => api.Client.PutAsJsonAsync("/api/admin/menu", menu);

    [Fact]
    public async Task Kiosk_shows_only_items_on_the_menu()
    {
        var menu = await api.Client.GetFromJsonAsync<JsonElement>("/api/menu");
        var names = menu.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("name").GetString()).ToList();
        Assert.Contains("Green Boost", names);
        Assert.DoesNotContain("Water cup", names);
    }

    [Fact]
    public async Task Staff_add_edit_hide_and_remove_items_and_extras_and_set_the_punch_card()
    {
        var menu = await AdminMenu();
        menu["items"]!.AsArray().Add(new JsonObject
        {
            ["name"] = "Mango Lassi", ["category"] = "Smoothie", ["description"] = "Mango, yoghurt and cardamom.",
            ["priceS"] = 20, ["priceM"] = 25, ["priceL"] = 30, ["isFree"] = false, ["onMenu"] = true,
        });
        Item(menu, "Green Boost")["priceM"] = 25.5m;
        Item(menu, "Berry Blast")["onMenu"] = false;
        menu["items"]!.AsArray().Remove(Item(menu, "Citrus Mint"));
        menu["extras"]!.AsArray().Add(new JsonObject { ["name"] = "Chia", ["isFree"] = true });
        menu["punchCardSize"] = 8;

        var response = await Save(menu);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var kiosk = await api.Client.GetFromJsonAsync<JsonObject>("/api/menu");
        var names = kiosk!["items"]!.AsArray().Select(i => (string)i!["name"]!).ToList();
        Assert.Contains("Mango Lassi", names);
        Assert.DoesNotContain("Berry Blast", names);
        Assert.DoesNotContain("Citrus Mint", names);
        Assert.Equal(25.5m, (decimal)Item(kiosk, "Green Boost")["priceM"]!);
        Assert.Contains(kiosk["extras"]!.AsArray(), e => (string)e!["name"]! == "Chia" && (bool)e["isFree"]!);
        Assert.Equal(8, (int)kiosk["punchCardSize"]!);
    }

    [Fact]
    public async Task Menu_changes_never_change_a_saved_order()
    {
        var itemId = await api.ItemId("Carrot Ginger");
        var placed = await api.PlaceOrder(new
        {
            lines = new[] { new { menuItemId = itemId, size = "L", quantity = 1 } },
            name = "Noa", phone = "0501112233", slotId = await api.AddSlot(5),
        });
        var orderId = (await placed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("orderId").GetInt32();

        var menu = await AdminMenu();
        var item = Item(menu, "Carrot Ginger");
        item["name"] = "Carrot Zing";
        item["priceL"] = 99;
        Assert.Equal(HttpStatusCode.OK, (await Save(menu)).StatusCode);

        await using var db = await api.Db();
        var line = await db.QuerySingleAsync<(string Name, decimal Price)>(
            "SELECT item_name, unit_price FROM order_lines WHERE order_id = @orderId", new { orderId });
        Assert.Equal(("Carrot Ginger", 28m), line);
    }

    [Theory]
    [InlineData("missing price")]
    [InlineData("negative price")]
    [InlineData("no name")]
    [InlineData("unknown category")]
    [InlineData("duplicate name")]
    [InlineData("punch card too small")]
    [InlineData("paid extra without price")]
    [InlineData("empty item")]
    [InlineData("empty extra")]
    public async Task Bad_menus_are_rejected_and_nothing_changes(string problem)
    {
        var before = (await AdminMenu()).ToJsonString();
        var menu = await AdminMenu();
        var item = Item(menu, "Peanut Power");
        switch (problem)
        {
            case "missing price": item["priceS"] = null; break;
            case "negative price": item["priceM"] = -1; break;
            case "no name": item["name"] = " "; break;
            case "unknown category": item["category"] = "Soup"; break;
            case "duplicate name": item["name"] = "Vanilla Oat"; break;
            case "punch card too small": menu["punchCardSize"] = 1; break;
            case "paid extra without price": menu["extras"]!.AsArray()[0]!["price"] = null; break;
            case "empty item": menu["items"]!.AsArray().Add(null); break;
            case "empty extra": menu["extras"]!.AsArray().Add(null); break;
        }

        var response = await Save(menu);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(before, (await AdminMenu()).ToJsonString());
    }
}
