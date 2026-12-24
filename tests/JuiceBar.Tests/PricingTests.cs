using JuiceBar.Api.Menu;
using JuiceBar.Api.Orders;

namespace JuiceBar.Tests;

public class PricingTests
{
    private static readonly MenuItem GreenBoost = Item(1, "Green Boost", 19, 24, 29);
    private static readonly MenuItem BerryBlast = Item(2, "Berry Blast", 21, 26, 31);
    private static readonly MenuItem WaterCup = new() { Id = 3, Name = "Water cup", IsFree = true, OnMenu = true };
    private static readonly Extra Ginger = new() { Id = 1, Name = "Ginger", Price = 3 };
    private static readonly Extra Ice = new() { Id = 2, Name = "Ice", IsFree = true };
    private static readonly Coupon Fresh10 = new("FRESH10", 10);

    private static readonly ResolvedLine[] DesignBasket =
    [
        new(GreenBoost, "M", 2, [Ginger]),
        new(BerryBlast, "L", 1, []),
    ];

    [Fact]
    public void Design_basket_totals_85()
    {
        var quote = Pricing.Calculate(DesignBasket, null, 10, null);
        Assert.Equal(54m, quote.Lines[0].LineTotal);
        Assert.Equal(31m, quote.Lines[1].LineTotal);
        Assert.Equal(85m, quote.Subtotal);
        Assert.Equal(85m, quote.Total);
    }

    [Fact]
    public void Design_basket_with_FRESH10_totals_76_50()
    {
        var quote = Pricing.Calculate(DesignBasket, null, 10, Fresh10);
        Assert.Equal(8.50m, quote.CouponDiscount);
        Assert.Equal(76.50m, quote.Total);
    }

    [Fact]
    public void Design_punch_card_goes_from_4_to_7()
    {
        var quote = Pricing.Calculate(DesignBasket, 4, 10, Fresh10);
        Assert.Equal(new PunchCardResult(4, 7, 10, 0), quote.PunchCard);
        Assert.Equal(76.50m, quote.Total);
    }

    [Fact]
    public void Reaching_the_card_size_frees_the_cheapest_drink_but_not_its_extras()
    {
        // 8 punches + 3 drinks: the 10th drink is free, the card restarts at 1.
        var quote = Pricing.Calculate(DesignBasket, 8, 10, null);
        Assert.Equal(new PunchCardResult(8, 1, 10, 1), quote.PunchCard);
        Assert.Equal(24m, quote.PunchDiscount); // a Green Boost M; its Ginger is still charged
        Assert.Equal(1, quote.Lines[0].FreeUnits);
        Assert.Equal(61m, quote.Total);
    }

    [Fact]
    public void Coupon_applies_after_the_free_drink()
    {
        var quote = Pricing.Calculate(DesignBasket, 9, 10, Fresh10);
        Assert.Equal(24m, quote.PunchDiscount);
        Assert.Equal(6.10m, quote.CouponDiscount); // 10% of 61
        Assert.Equal(54.90m, quote.Total);
    }

    [Fact]
    public void A_big_order_can_earn_more_than_one_free_drink()
    {
        var quote = Pricing.Calculate([new(BerryBlast, "S", 25, [])], 0, 10, null);
        Assert.Equal(new PunchCardResult(0, 5, 10, 2), quote.PunchCard);
        Assert.Equal(42m, quote.PunchDiscount);
    }

    [Theory]
    [InlineData(8, 5)]
    [InlineData(9, 2)]
    public void A_card_fuller_than_a_shrunk_size_is_one_drink_away_from_one_free(int punches, int newSize)
    {
        var quote = Pricing.Calculate([new(GreenBoost, "S", 1, [])], punches, newSize, null);
        Assert.Equal(new PunchCardResult(newSize - 1, 0, newSize, 1), quote.PunchCard);
        Assert.Equal(0m, quote.Total);
    }

    [Fact]
    public void Free_items_and_free_extras_cost_nothing_and_earn_no_punches()
    {
        var quote = Pricing.Calculate([new(WaterCup, "M", 3, [Ice]), new(GreenBoost, "S", 1, [Ice])], 9, 10, null);
        Assert.Equal(19m, quote.Subtotal);
        Assert.Equal(new PunchCardResult(9, 0, 10, 1), quote.PunchCard);
        Assert.Equal(0m, quote.Total);
        Assert.Equal(0, quote.Lines[0].FreeUnits);
    }

    [Fact]
    public void Coupon_rounds_to_the_agora()
    {
        var quote = Pricing.Calculate([new(Item(9, "Odd", 18.35m, 20, 21), "S", 1, [])], null, 10, Fresh10);
        Assert.Equal(1.84m, quote.CouponDiscount); // 1.835 rounds away from zero
        Assert.Equal(16.51m, quote.Total);
    }

    private static MenuItem Item(int id, string name, decimal s, decimal m, decimal l) =>
        new() { Id = id, Name = name, PriceS = s, PriceM = m, PriceL = l, OnMenu = true };
}
