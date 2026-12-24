using System.Data;
using Dapper;

namespace JuiceBar.Api.Menu;

/// <summary>Menu reads and the all-in-one Save from Menu setup.</summary>
public static class MenuStore
{
    private const string ItemColumns = """
        id AS Id, name AS Name, category AS Category, description AS Description,
        price_s AS PriceS, price_m AS PriceM, price_l AS PriceL, is_free AS IsFree, on_menu AS OnMenu
        """;

    private const string ExtraColumns = "id AS Id, name AS Name, price AS Price, is_free AS IsFree";

    public static async Task<MenuResponse> Load(IDbConnection db, bool onMenuOnly)
    {
        var where = onMenuOnly ? "WHERE on_menu" : "";
        var items = await db.QueryAsync<MenuItem>($"SELECT {ItemColumns} FROM menu_items {where} ORDER BY sort_order, id");
        var extras = await db.QueryAsync<Extra>($"SELECT {ExtraColumns} FROM extras ORDER BY sort_order, id");
        return new MenuResponse(Categories.All, items.ToList(), extras.ToList(), await PunchCardSize(db));
    }

    public static Task<int> PunchCardSize(IDbConnection db, IDbTransaction? tx = null) =>
        db.ExecuteScalarAsync<int>("SELECT punch_card_size FROM settings WHERE id = 1", transaction: tx);

    public static async Task<Dictionary<int, MenuItem>> ItemsById(IDbConnection db, IEnumerable<int> ids, IDbTransaction? tx) =>
        (await db.QueryAsync<MenuItem>($"SELECT {ItemColumns} FROM menu_items WHERE id IN @ids", new { ids }, tx))
        .ToDictionary(i => i.Id!.Value);

    public static async Task<Dictionary<int, Extra>> ExtrasById(IDbConnection db, IEnumerable<int> ids, IDbTransaction? tx) =>
        (await db.QueryAsync<Extra>($"SELECT {ExtraColumns} FROM extras WHERE id IN @ids", new { ids }, tx))
        .ToDictionary(e => e.Id!.Value);

    /// <summary>Replaces the menu in one transaction: updates kept rows, inserts new ones, deletes missing ones.</summary>
    public static async Task Save(IDbConnection db, SaveMenuRequest menu)
    {
        Validate(menu);
        using var tx = db.BeginTransaction();

        var keptItems = menu.Items.Where(i => i.Id is not null).Select(i => i.Id!.Value).ToList();
        await db.ExecuteAsync("DELETE FROM menu_items WHERE id NOT IN @keptItems", new { keptItems }, tx);
        for (var n = 0; n < menu.Items.Count; n++)
        {
            var item = menu.Items[n];
            var row = new
            {
                item.Id, Name = item.Name.Trim(), item.Category, Description = (item.Description ?? "").Trim(),
                PriceS = item.IsFree ? null : item.PriceS, PriceM = item.IsFree ? null : item.PriceM,
                PriceL = item.IsFree ? null : item.PriceL, item.IsFree, item.OnMenu, SortOrder = n,
            };
            if (item.Id is null)
            {
                await db.ExecuteAsync("""
                    INSERT INTO menu_items (name, category, description, price_s, price_m, price_l, is_free, on_menu, sort_order)
                    VALUES (@Name, @Category, @Description, @PriceS, @PriceM, @PriceL, @IsFree, @OnMenu, @SortOrder)
                    """, row, tx);
            }
            else if (await db.ExecuteAsync("""
                    UPDATE menu_items SET name = @Name, category = @Category, description = @Description,
                        price_s = @PriceS, price_m = @PriceM, price_l = @PriceL, is_free = @IsFree,
                        on_menu = @OnMenu, sort_order = @SortOrder
                    WHERE id = @Id
                    """, row, tx) == 0)
            {
                throw ApiException.Invalid($"Item \"{item.Name}\" no longer exists. Reload Menu setup.");
            }
        }

        var keptExtras = menu.Extras.Where(e => e.Id is not null).Select(e => e.Id!.Value).ToList();
        await db.ExecuteAsync("DELETE FROM extras WHERE id NOT IN @keptExtras", new { keptExtras }, tx);
        for (var n = 0; n < menu.Extras.Count; n++)
        {
            var extra = menu.Extras[n];
            var row = new
            {
                extra.Id, Name = extra.Name.Trim(), Price = extra.IsFree ? null : extra.Price, extra.IsFree, SortOrder = n,
            };
            if (extra.Id is null)
            {
                await db.ExecuteAsync("""
                    INSERT INTO extras (name, price, is_free, sort_order) VALUES (@Name, @Price, @IsFree, @SortOrder)
                    """, row, tx);
            }
            else if (await db.ExecuteAsync("""
                    UPDATE extras SET name = @Name, price = @Price, is_free = @IsFree, sort_order = @SortOrder WHERE id = @Id
                    """, row, tx) == 0)
            {
                throw ApiException.Invalid($"Extra \"{extra.Name}\" no longer exists. Reload Menu setup.");
            }
        }

        await db.ExecuteAsync("UPDATE settings SET punch_card_size = @PunchCardSize WHERE id = 1", menu, tx);
        tx.Commit();
    }

    private static void Validate(SaveMenuRequest menu)
    {
        if (menu.Items is null || menu.Extras is null) throw ApiException.Invalid("Items and extras are required.");
        if (menu.Items.Any(i => i is null) || menu.Extras.Any(e => e is null))
            throw ApiException.Invalid("Items and extras cannot be empty.");
        if (menu.PunchCardSize is < 2 or > 100)
            throw ApiException.Invalid("Drinks to collect must be between 2 and 100.", "punchCardSize");

        foreach (var item in menu.Items)
        {
            var name = item.Name?.Trim() ?? "";
            if (name.Length is 0 or > 80) throw ApiException.Invalid("Every item needs a name of up to 80 characters.");
            if (!Categories.All.Contains(item.Category)) throw ApiException.Invalid($"\"{name}\" has an unknown category.");
            if ((item.Description?.Length ?? 0) > 200) throw ApiException.Invalid($"\"{name}\" has a description over 200 characters.");
            if (!item.IsFree && !(ValidPrice(item.PriceS) && ValidPrice(item.PriceM) && ValidPrice(item.PriceL)))
                throw ApiException.Invalid($"\"{name}\" needs a price for S, M and L, or must be marked free.");
        }
        foreach (var extra in menu.Extras)
        {
            var name = extra.Name?.Trim() ?? "";
            if (name.Length is 0 or > 80) throw ApiException.Invalid("Every extra needs a name of up to 80 characters.");
            if (!extra.IsFree && !ValidPrice(extra.Price))
                throw ApiException.Invalid($"Extra \"{name}\" needs a price, or must be marked free.");
        }
        if (HasDuplicate(menu.Items.Select(i => i.Name))) throw ApiException.Invalid("Two items have the same name.");
        if (HasDuplicate(menu.Extras.Select(e => e.Name))) throw ApiException.Invalid("Two extras have the same name.");
        if (HasDuplicate(menu.Items.Where(i => i.Id is not null).Select(i => i.Id.ToString()))
            || HasDuplicate(menu.Extras.Where(e => e.Id is not null).Select(e => e.Id.ToString())))
            throw ApiException.Invalid("The same item or extra appears twice.");
    }

    private static bool ValidPrice(decimal? price) =>
        price is > 0m and <= 1000m && price.Value == Math.Round(price.Value, 2);

    private static bool HasDuplicate(IEnumerable<string?> names) =>
        names.Select(n => n?.Trim().ToLowerInvariant()).GroupBy(n => n).Any(g => g.Count() > 1);
}
