using JuiceBar.Api;
using JuiceBar.Api.Menu;
using JuiceBar.Api.Orders;
using MySqlConnector;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton(_ => new MySqlDataSource(
    builder.Configuration.GetConnectionString("JuiceBar")
    ?? throw new InvalidOperationException("ConnectionStrings:JuiceBar is not set.")));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<Branch>();
builder.Services.AddScoped<OrderService>();
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [])
    .AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();

// Rule breaks become { code, message, field } with their status; malformed JSON becomes a 400.
app.Use(async (context, next) =>
{
    try
    {
        await next(context);
    }
    catch (ApiException e)
    {
        context.Response.StatusCode = e.Status;
        await context.Response.WriteAsJsonAsync(new ApiError(e.Code, e.Message, e.Field));
    }
    catch (BadHttpRequestException)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsJsonAsync(new ApiError("invalid", "The request could not be read.", null));
    }
});
app.UseCors();

var api = app.MapGroup("/api");

api.MapGet("/menu", async (MySqlDataSource ds) =>
{
    await using var db = await ds.OpenConnectionAsync();
    return await MenuStore.Load(db, onMenuOnly: true);
});

api.MapGet("/admin/menu", async (MySqlDataSource ds) =>
{
    await using var db = await ds.OpenConnectionAsync();
    return await MenuStore.Load(db, onMenuOnly: false);
});

api.MapPut("/admin/menu", async (SaveMenuRequest menu, MySqlDataSource ds) =>
{
    await using var db = await ds.OpenConnectionAsync();
    await MenuStore.Save(db, menu);
    return await MenuStore.Load(db, onMenuOnly: false);
});

api.MapGet("/slots", (MySqlDataSource ds, Branch branch) => Slots.Upcoming(ds, branch));

api.MapPost("/orders/quote", (QuoteRequest request, OrderService orders) => orders.QuoteAsync(request));

api.MapPost("/orders", async (PlaceOrderRequest request, OrderService orders) =>
{
    var order = await orders.PlaceAsync(request);
    return Results.Created($"/api/orders/{order.OrderId}", order);
});

app.Run();

public partial class Program;
