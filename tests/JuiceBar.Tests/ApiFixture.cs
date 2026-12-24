using System.Net.Http.Json;
using Dapper;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace JuiceBar.Tests;

/// <summary>
/// A fresh database per test class, built from the scripts in db/ on the Docker Compose MySQL,
/// and the real API running against it. Needs `docker compose up -d` first.
/// </summary>
public sealed class ApiFixture : IAsyncLifetime
{
    private static readonly string ServerConnection =
        Environment.GetEnvironmentVariable("JUICEBAR_TEST_MYSQL")
        ?? "Server=localhost;Port=3307;User=root;Password=juicebar";

    private readonly string _database = $"juicebar_test_{Guid.NewGuid():N}"[..30];
    private WebApplicationFactory<Program> _factory = null!;

    public string ConnectionString => $"{ServerConnection};Database={_database}";
    public HttpClient Client { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await using (var server = new MySqlConnection(ServerConnection))
        {
            await server.OpenAsync();
            await server.ExecuteAsync($"CREATE DATABASE {_database}");
        }
        foreach (var script in new[] { "schema.sql", "starter-menu.sql", "seed.sql" }) await RunScript(script);

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            b.UseSetting("ConnectionStrings:JuiceBar", ConnectionString));
        Client = _factory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await using var server = new MySqlConnection(ServerConnection);
        await server.ExecuteAsync($"DROP DATABASE IF EXISTS {_database}");
    }

    public async Task<MySqlConnection> Db()
    {
        var db = new MySqlConnection(ConnectionString);
        await db.OpenAsync();
        return db;
    }

    public async Task RunScript(string file)
    {
        await using var db = await Db();
        await db.ExecuteAsync(await File.ReadAllTextAsync(DbScript(file)));
    }

    /// <summary>The same API and database, with the branch clock stopped at a local time.</summary>
    public HttpClient ClientAt(DateTime branchTime)
    {
        var utc = TimeZoneInfo.ConvertTimeToUtc(branchTime, TimeZoneInfo.FindSystemTimeZoneById("Asia/Jerusalem"));
        return _factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
            services.AddSingleton<TimeProvider>(new StoppedClock(utc)))).CreateClient();
    }

    private sealed class StoppedClock(DateTime utc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utc);
    }

    /// <summary>Adds a pickup slot far in the future (or in the past) and returns its id.</summary>
    public async Task<int> AddSlot(int capacity, DateTime? startsAt = null)
    {
        await using var db = await Db();
        return await db.ExecuteScalarAsync<int>(
            "INSERT INTO pickup_slots (starts_at, capacity) VALUES (@at, @capacity); SELECT LAST_INSERT_ID();",
            new { at = startsAt ?? new DateTime(2099, 1, 1).AddMinutes(Random.Shared.Next(0, 500_000) * 10), capacity });
    }

    public async Task<int> ItemId(string name)
    {
        await using var db = await Db();
        return await db.ExecuteScalarAsync<int>("SELECT id FROM menu_items WHERE name = @name", new { name });
    }

    public async Task<int> ExtraId(string name)
    {
        await using var db = await Db();
        return await db.ExecuteScalarAsync<int>("SELECT id FROM extras WHERE name = @name", new { name });
    }

    public Task<HttpResponseMessage> PlaceOrder(object body) => Client.PostAsJsonAsync("/api/orders", body);

    private static string DbScript(string file)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "db", file);
            if (File.Exists(path)) return path;
        }
        throw new FileNotFoundException($"db/{file} not found above {AppContext.BaseDirectory}");
    }
}
