using JuiceBar.Api.Menu;

namespace JuiceBar.Api.Orders;

public sealed record ResolvedLine(MenuItem Item, string Size, int Quantity, IReadOnlyList<Extra> Extras);

public sealed record Coupon(string Code, decimal PercentOff);

public sealed record PricedExtra(int Id, string Name, decimal Price);

public sealed record PricedLine(
    int MenuItemId, string Name, string Size, int Quantity, decimal UnitPrice,
    IReadOnlyList<PricedExtra> Extras, decimal ExtrasPrice, decimal LineTotal, int FreeUnits);

public sealed record PunchCardResult(int Before, int After, int Size, int FreeDrinks);

public sealed record Quote(
    IReadOnlyList<PricedLine> Lines, decimal Subtotal, decimal PunchDiscount,
    string? CouponCode, decimal? CouponPercent, decimal CouponDiscount, decimal Total,
    PunchCardResult? PunchCard);

/// <summary>
/// All price rules, with no database. Rules (see README "Decisions"):
/// every paid drink earns one punch; each time the card reaches its size, the cheapest paid drink
/// in the order is free at its size price (extras on it are still charged) and the card restarts;
/// the coupon then takes its percentage off what is left, rounded to 0.01.
/// </summary>
public static class Pricing
{
    public static Quote Calculate(IReadOnlyList<ResolvedLine> lines, int? punchesBefore, int cardSize, Coupon? coupon)
    {
        var priced = lines.Select(l =>
        {
            var unit = l.Item.PriceFor(l.Size);
            var extras = l.Extras.Select(e => new PricedExtra(e.Id!.Value, e.Name, e.ChargedPrice)).ToList();
            var extrasPrice = extras.Sum(e => e.Price);
            return new PricedLine(l.Item.Id!.Value, l.Item.Name, l.Size, l.Quantity, unit, extras, extrasPrice,
                l.Quantity * (unit + extrasPrice), 0);
        }).ToList();
        var subtotal = priced.Sum(l => l.LineTotal);

        PunchCardResult? card = null;
        var punchDiscount = 0m;
        if (punchesBefore is { } saved)
        {
            // Staff may have shrunk the card since these punches were saved: a full card is one drink from free.
            var before = Math.Min(saved, cardSize - 1);
            var earning = lines.Where(l => !l.Item.IsFree).Sum(l => l.Quantity);
            var freeDrinks = (before + earning) / cardSize;
            card = new PunchCardResult(before, (before + earning) % cardSize, cardSize, freeDrinks);

            var freeUnits = priced
                .Select((line, index) => (line, index))
                .Where(x => !lines[x.index].Item.IsFree)
                .SelectMany(x => Enumerable.Repeat(x, x.line.Quantity))
                .OrderBy(x => x.line.UnitPrice).ThenBy(x => x.index)
                .Take(freeDrinks)
                .ToList();
            punchDiscount = freeUnits.Sum(x => x.line.UnitPrice);
            foreach (var group in freeUnits.GroupBy(x => x.index))
                priced[group.Key] = priced[group.Key] with { FreeUnits = group.Count() };
        }

        var couponDiscount = coupon is null
            ? 0m
            : Math.Round((subtotal - punchDiscount) * coupon.PercentOff / 100m, 2, MidpointRounding.AwayFromZero);

        return new Quote(priced, subtotal, punchDiscount, coupon?.Code, coupon?.PercentOff, couponDiscount,
            subtotal - punchDiscount - couponDiscount, card);
    }
}
