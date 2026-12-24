using System.Data;
using Dapper;
using JuiceBar.Api.Menu;
using MySqlConnector;

namespace JuiceBar.Api.Orders;

public sealed record OrderLineRequest(int MenuItemId, string Size, int Quantity, IReadOnlyList<int>? ExtraIds);

public sealed record QuoteRequest(IReadOnlyList<OrderLineRequest> Lines, string? Phone, string? CouponCode);

public sealed record PlaceOrderRequest(
    IReadOnlyList<OrderLineRequest> Lines, string? Phone, string? CouponCode, string? Name, int SlotId);

public sealed record PlacedOrder(int OrderId, DateOnly PickupDate, bool IsToday, string PickupTime, string Name, Quote Quote);

public sealed class OrderService(MySqlDataSource dataSource, Branch branch)
{
    private const int MaxLines = 30;
    private const int MaxQuantity = 20;

    /// <summary>Prices a basket without saving it. Used by the basket and the checkout summary.</summary>
    public async Task<Quote> QuoteAsync(QuoteRequest request)
    {
        var phone = OptionalPhone(request.Phone);
        await using var db = await dataSource.OpenConnectionAsync();
        var lines = await Resolve(db, null, request.Lines);
        var coupon = await FindCoupon(db, null, request.CouponCode);
        var punches = phone is null
            ? (int?)null
            : await db.ExecuteScalarAsync<int?>("SELECT punches FROM punch_cards WHERE phone = @phone", new { phone }) ?? 0;
        return Pricing.Calculate(lines, punches, await MenuStore.PunchCardSize(db), coupon);
    }

    /// <summary>
    /// Places an order in one transaction: locks the slot row, checks capacity, locks the punch card,
    /// prices the basket from saved prices, then saves the order with copies of names and prices.
    /// Lock order is always slot then punch card. A deadlock is tried again, three attempts in all.
    /// </summary>
    public async Task<PlacedOrder> PlaceAsync(PlaceOrderRequest request)
    {
        var name = request.Name?.Trim() ?? "";
        if (name.Length is 0 or > 100) throw ApiException.Invalid("Please enter your name.", "name");
        var phone = Phone.Normalize(request.Phone)
            ?? throw ApiException.Invalid("Please enter a valid mobile phone number.", "phone");

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await PlaceOnce(request, name, phone);
            }
            catch (MySqlException e) when (e.ErrorCode == MySqlErrorCode.LockDeadlock && attempt < 3)
            {
                // Rolled back by MySQL; try the whole transaction again.
            }
        }
    }

    private async Task<PlacedOrder> PlaceOnce(PlaceOrderRequest request, string name, string phone)
    {
        await using var db = await dataSource.OpenConnectionAsync();
        await using var tx = await db.BeginTransactionAsync(IsolationLevel.ReadCommitted);

        var slot = await db.QuerySingleOrDefaultAsync<SlotRow>(
            "SELECT id AS Id, starts_at AS StartsAt, capacity AS Capacity, booked AS Booked FROM pickup_slots WHERE id = @SlotId FOR UPDATE",
            request, tx) ?? throw ApiException.Invalid("Please choose a pickup time.", "slotId");
        if (slot.StartsAt <= branch.Now)
            throw ApiException.Invalid($"{slot.StartsAt:HH:mm} has already passed. Please choose another pickup time.", "slotId");
        if (slot.Booked >= slot.Capacity)
            throw new ApiException(StatusCodes.Status409Conflict, "slot_full",
                $"{slot.StartsAt:HH:mm} just filled up. Please choose another pickup time.", "slotId");

        var lines = await Resolve(db, tx, request.Lines);
        var coupon = await FindCoupon(db, tx, request.CouponCode);

        // Creates the card, or locks the existing one. INSERT IGNORE would only take a shared lock on an existing
        // card, and two orders that both hold one deadlock as soon as either updates it.
        await db.ExecuteAsync(
            "INSERT INTO punch_cards (phone, punches) VALUES (@phone, 0) ON DUPLICATE KEY UPDATE phone = phone", new { phone }, tx);
        var punches = await db.ExecuteScalarAsync<int>(
            "SELECT punches FROM punch_cards WHERE phone = @phone", new { phone }, tx);
        var quote = Pricing.Calculate(lines, punches, await MenuStore.PunchCardSize(db, tx), coupon);

        await db.ExecuteAsync("UPDATE pickup_slots SET booked = booked + 1 WHERE id = @Id", slot, tx);
        await db.ExecuteAsync("UPDATE punch_cards SET punches = @After WHERE phone = @phone",
            new { quote.PunchCard!.After, phone }, tx);

        var orderId = await db.ExecuteScalarAsync<int>("""
            INSERT INTO orders (slot_id, customer_name, phone, coupon_code, coupon_percent, subtotal,
                                punch_discount, coupon_discount, total, punches_after)
            VALUES (@SlotId, @name, @phone, @CouponCode, @CouponPercent, @Subtotal,
                    @PunchDiscount, @CouponDiscount, @Total, @After);
            SELECT LAST_INSERT_ID();
            """,
            new
            {
                SlotId = slot.Id, name, phone, quote.CouponCode, quote.CouponPercent, quote.Subtotal,
                quote.PunchDiscount, quote.CouponDiscount, quote.Total, quote.PunchCard.After,
            }, tx);

        foreach (var line in quote.Lines)
        {
            var lineId = await db.ExecuteScalarAsync<int>("""
                INSERT INTO order_lines (order_id, menu_item_id, item_name, size, quantity, unit_price,
                                         extras_price, line_total, free_units)
                VALUES (@orderId, @MenuItemId, @Name, @Size, @Quantity, @UnitPrice, @ExtrasPrice, @LineTotal, @FreeUnits);
                SELECT LAST_INSERT_ID();
                """,
                new
                {
                    orderId, line.MenuItemId, line.Name, line.Size, line.Quantity, line.UnitPrice,
                    line.ExtrasPrice, line.LineTotal, line.FreeUnits,
                }, tx);
            foreach (var extra in line.Extras)
                await db.ExecuteAsync("""
                    INSERT INTO order_line_extras (order_line_id, extra_id, extra_name, price)
                    VALUES (@lineId, @Id, @Name, @Price)
                    """, new { lineId, extra.Id, extra.Name, extra.Price }, tx);
        }

        await tx.CommitAsync();
        return new PlacedOrder(orderId, DateOnly.FromDateTime(slot.StartsAt), slot.StartsAt.Date == branch.Now.Date,
            slot.StartsAt.ToString("HH:mm"), name, quote);
    }

    /// <summary>Checks the basket against the saved menu: hidden or removed items and bad quantities are rejected.</summary>
    private static async Task<List<ResolvedLine>> Resolve(MySqlConnection db, MySqlTransaction? tx, IReadOnlyList<OrderLineRequest>? lines)
    {
        if (lines is null || lines.Count == 0) throw ApiException.Invalid("Your basket is empty.", "lines");
        if (lines.Count > MaxLines) throw ApiException.Invalid($"A basket can hold up to {MaxLines} lines.", "lines");
        if (lines.Any(l => l is null)) throw ApiException.Invalid("A basket line cannot be empty.", "lines");

        var items = await MenuStore.ItemsById(db, lines.Select(l => l.MenuItemId).Distinct(), tx);
        var extras = await MenuStore.ExtrasById(db, lines.SelectMany(l => l.ExtraIds ?? []).Distinct(), tx);

        return lines.Select(l =>
        {
            if (!items.TryGetValue(l.MenuItemId, out var item) || !item.OnMenu)
                throw ApiException.Invalid($"{item?.Name ?? "An item in your basket"} is no longer on the menu.", "lines");
            if (!Sizes.All.Contains(l.Size))
                throw ApiException.Invalid($"Size must be S, M or L for {item.Name}.", "lines");
            if (l.Quantity is < 1 or > MaxQuantity)
                throw ApiException.Invalid($"Quantity must be between 1 and {MaxQuantity} for {item.Name}.", "lines");
            var ids = l.ExtraIds ?? [];
            if (ids.Distinct().Count() != ids.Count)
                throw ApiException.Invalid($"An extra is listed twice on {item.Name}.", "lines");
            var lineExtras = ids.Select(id => extras.TryGetValue(id, out var e)
                ? e
                : throw ApiException.Invalid($"An extra on {item.Name} is no longer available.", "lines")).ToList();
            return new ResolvedLine(item, l.Size, l.Quantity, lineExtras);
        }).ToList();
    }

    private static async Task<Coupon?> FindCoupon(MySqlConnection db, MySqlTransaction? tx, string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var normalized = code.Trim().ToUpperInvariant();
        return await db.QuerySingleOrDefaultAsync<Coupon>(
                   "SELECT code AS Code, percent_off AS PercentOff FROM coupons WHERE code = @normalized AND active",
                   new { normalized }, tx)
               ?? throw new ApiException(StatusCodes.Status400BadRequest, "coupon_invalid",
                   $"{normalized} isn't a valid coupon code.", "couponCode");
    }

    private static string? OptionalPhone(string? raw) =>
        string.IsNullOrWhiteSpace(raw)
            ? null
            : Phone.Normalize(raw) ?? throw ApiException.Invalid("Please enter a valid mobile phone number.", "phone");

    private sealed class SlotRow
    {
        public int Id { get; init; }
        public DateTime StartsAt { get; init; }
        public int Capacity { get; init; }
        public int Booked { get; init; }
    }
}
