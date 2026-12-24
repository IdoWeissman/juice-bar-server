using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace JuiceBar.Tests;

public class OrderTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    private async Task<object[]> DesignLines() =>
    [
        new { menuItemId = await api.ItemId("Green Boost"), size = "M", quantity = 2, extraIds = new[] { await api.ExtraId("Ginger") } },
        new { menuItemId = await api.ItemId("Berry Blast"), size = "L", quantity = 1, extraIds = Array.Empty<int>() },
    ];

    private async Task<object[]> OneDrink() =>
        [new { menuItemId = await api.ItemId("Citrus Mint"), size = "S", quantity = 1 }];

    private static string NewPhone() => "05" + Random.Shared.NextInt64(10_000_000, 99_999_999);

    [Fact]
    public async Task Order_is_priced_on_the_server_and_saved_with_copies_of_names_and_prices()
    {
        var slotId = await api.AddSlot(5);
        var response = await api.PlaceOrder(new
        {
            lines = await DesignLines(), name = " Noa Levi ", phone = "050-555-0142", couponCode = "fresh10", slotId,
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(76.50m, body.GetProperty("quote").GetProperty("total").GetDecimal());
        var orderId = body.GetProperty("orderId").GetInt32();

        await using var db = await api.Db();
        var order = await db.QuerySingleAsync<(string Name, string Phone, string Coupon, decimal Subtotal, decimal CouponDiscount, decimal Total)>(
            "SELECT customer_name, phone, coupon_code, subtotal, coupon_discount, total FROM orders WHERE id = @orderId", new { orderId });
        Assert.Equal(("Noa Levi", "0505550142", "FRESH10", 85m, 8.50m, 76.50m), order);

        var lines = (await db.QueryAsync<(string Name, string Size, int Qty, decimal Unit, decimal Extras, decimal Total)>(
            "SELECT item_name, size, quantity, unit_price, extras_price, line_total FROM order_lines WHERE order_id = @orderId ORDER BY id",
            new { orderId })).ToList();
        Assert.Equal([("Green Boost", "M", 2, 24m, 3m, 54m), ("Berry Blast", "L", 1, 31m, 0m, 31m)], lines);
        Assert.Equal("Ginger", await db.ExecuteScalarAsync<string>(
            "SELECT e.extra_name FROM order_line_extras e JOIN order_lines l ON l.id = e.order_line_id WHERE l.order_id = @orderId",
            new { orderId }));
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT booked FROM pickup_slots WHERE id = @slotId", new { slotId }));
    }

    [Fact]
    public async Task Prices_sent_by_the_browser_are_ignored()
    {
        var response = await api.PlaceOrder(new
        {
            lines = new[] { new { menuItemId = await api.ItemId("Berry Blast"), size = "L", quantity = 1, unitPrice = 0.01m } },
            total = 0.01m, name = "Dan", phone = NewPhone(), slotId = await api.AddSlot(5),
        });
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(31m, body.GetProperty("quote").GetProperty("total").GetDecimal());
    }

    [Fact]
    public async Task Two_orders_racing_for_the_last_place_one_wins_the_other_gets_just_filled_up()
    {
        var slotId = await api.AddSlot(capacity: 1);
        var lines = await OneDrink();

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            api.PlaceOrder(new { lines, name = "Racer", phone = NewPhone(), slotId })));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        var losers = responses.Where(r => r.StatusCode != HttpStatusCode.Created).ToList();
        Assert.Equal(7, losers.Count);
        foreach (var loser in losers)
        {
            Assert.Equal(HttpStatusCode.Conflict, loser.StatusCode);
            var error = await loser.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("slot_full", error.GetProperty("code").GetString());
            Assert.Contains("just filled up", error.GetProperty("message").GetString());
        }

        await using var db = await api.Db();
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT booked FROM pickup_slots WHERE id = @slotId", new { slotId }));
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM orders WHERE slot_id = @slotId", new { slotId }));
    }

    [Fact]
    public async Task Orders_at_once_on_one_phone_keep_the_punch_count_right()
    {
        var phone = NewPhone();
        var lines = await OneDrink();
        // A slot each, so that only the punch card can make the orders wait for each other.
        var slotIds = new List<int>();
        for (var n = 0; n < 12; n++) slotIds.Add(await api.AddSlot(capacity: 1));

        // 12 single-drink orders at once on a 10-drink card: exactly one free drink, card ends at 2.
        var responses = await Task.WhenAll(slotIds.Select(slotId =>
            api.PlaceOrder(new { lines, name = "Same phone", phone, slotId })));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        await using var db = await api.Db();
        Assert.Equal(2, await db.ExecuteScalarAsync<int>("SELECT punches FROM punch_cards WHERE phone = @phone", new { phone }));
        Assert.Equal(1, await db.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM orders WHERE phone = @phone AND punch_discount > 0", new { phone }));
    }

    [Fact]
    public async Task Quote_shows_punch_card_progress_for_a_phone()
    {
        var phone = NewPhone();
        await api.PlaceOrder(new { lines = await DesignLines(), name = "Noa", phone, slotId = await api.AddSlot(5) });

        var response = await api.Client.PostAsJsonAsync("/api/orders/quote", new { lines = await DesignLines(), phone, couponCode = "FRESH10" });
        var punchCard = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("punchCard");
        Assert.Equal(3, punchCard.GetProperty("before").GetInt32());
        Assert.Equal(6, punchCard.GetProperty("after").GetInt32());
    }

    [Theory]
    [InlineData("+972 50-555-0199")]
    [InlineData("972505550199")]
    [InlineData("00972505550199")]
    [InlineData("+972 (0)50-555-0199")]
    public async Task A_number_with_the_country_code_uses_the_same_punch_card(string international)
    {
        await using var db = await api.Db();
        await db.ExecuteAsync("REPLACE INTO punch_cards (phone, punches) VALUES ('0505550199', 4)");

        var response = await api.PlaceOrder(new
        {
            lines = await OneDrink(), name = "Noa", phone = international, slotId = await api.AddSlot(5),
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(5, await db.ExecuteScalarAsync<int>("SELECT punches FROM punch_cards WHERE phone = '0505550199'"));
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM punch_cards WHERE phone LIKE '%972505550199'"));
    }

    public static TheoryData<string, object> BadOrders => new()
    {
        { "empty basket", new { lines = Array.Empty<object>() } },
        { "unknown item", new { lines = new[] { new { menuItemId = 999_999, size = "M", quantity = 1 } } } },
        { "hidden item", new { lines = new[] { new { menuItemId = -1, size = "M", quantity = 1 } } } },
        { "null line", new { lines = new object?[] { null } } },
        { "quantity zero", new { lines = new[] { new { menuItemId = -2, size = "M", quantity = 0 } } } },
        { "quantity too big", new { lines = new[] { new { menuItemId = -2, size = "M", quantity = 21 } } } },
        { "bad size", new { lines = new[] { new { menuItemId = -2, size = "XL", quantity = 1 } } } },
        { "unknown extra", new { lines = new[] { new { menuItemId = -2, size = "M", quantity = 1, extraIds = new[] { 999_999 } } } } },
        { "extra twice", new { lines = new[] { new { menuItemId = -2, size = "M", quantity = 1, extraIds = new[] { -3, -3 } } } } },
        { "bad coupon", new { couponCode = "FREE100" } },
        { "inactive coupon", new { couponCode = "OLD20" } },
        { "missing name", new { name = "  " } },
        { "missing phone", new { phone = "" } },
        { "bad phone", new { phone = "12ab" } },
        { "country code with too few digits", new { phone = "+972 50 555" } },
        { "missing slot", new { slotId = 0 } },
    };

    /// <summary>Each case overrides one part of a valid order. Ids -1/-2/-3 stand for Water cup (hidden),
    /// Green Boost and Ginger.</summary>
    [Theory]
    [MemberData(nameof(BadOrders))]
    public async Task Bad_orders_are_rejected_and_nothing_is_saved(string because, object overrides)
    {
        var slotId = await api.AddSlot(5);
        await using var db = await api.Db();
        await db.ExecuteAsync("INSERT IGNORE INTO coupons (code, percent_off, active) VALUES ('OLD20', 20, FALSE)");
        var order = new Dictionary<string, object?>
        {
            ["lines"] = await OneDrink(), ["name"] = "Noa", ["phone"] = NewPhone(), ["couponCode"] = null, ["slotId"] = slotId,
        };
        var json = JsonSerializer.Serialize(overrides)
            .Replace("-1", (await api.ItemId("Water cup")).ToString())
            .Replace("-2", (await api.ItemId("Green Boost")).ToString())
            .Replace("-3", (await api.ExtraId("Ginger")).ToString());
        foreach (var prop in JsonDocument.Parse(json).RootElement.EnumerateObject())
            order[prop.Name] = prop.Value;

        var response = await api.PlaceOrder(order);

        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{because}: got {response.StatusCode}");
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT booked FROM pickup_slots WHERE id = @slotId", new { slotId }));
    }
}
