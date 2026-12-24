namespace JuiceBar.Api.Menu;

public static class Sizes
{
    public static readonly string[] All = ["S", "M", "L"];
}

public sealed class MenuItem
{
    public int? Id { get; init; }
    public string Name { get; init; } = "";
    public string Category { get; init; } = "";
    public string Description { get; init; } = "";
    public decimal? PriceS { get; init; }
    public decimal? PriceM { get; init; }
    public decimal? PriceL { get; init; }
    public bool IsFree { get; init; }
    public bool OnMenu { get; init; }

    public decimal PriceFor(string size) => IsFree
        ? 0m
        : size switch
        {
            "S" => PriceS!.Value,
            "M" => PriceM!.Value,
            "L" => PriceL!.Value,
            _ => throw new ArgumentOutOfRangeException(nameof(size)),
        };
}

public sealed class Extra
{
    public int? Id { get; init; }
    public string Name { get; init; } = "";
    public decimal? Price { get; init; }
    public bool IsFree { get; init; }

    public decimal ChargedPrice => IsFree ? 0m : Price!.Value;
}

public static class Categories
{
    public static readonly string[] All = ["Juice", "Smoothie", "Protein shake"];
}

/// <summary>Menu setup's Save: the whole menu. Id is null on items and extras not saved yet;
/// saved ones left out are removed.</summary>
public sealed record SaveMenuRequest(IReadOnlyList<MenuItem> Items, IReadOnlyList<Extra> Extras, int PunchCardSize);

/// <summary>The menu as staff (all items) or the kiosk (only items on the menu) see it.</summary>
public sealed record MenuResponse(
    IReadOnlyList<string> Categories, IReadOnlyList<MenuItem> Items, IReadOnlyList<Extra> Extras, int PunchCardSize);
