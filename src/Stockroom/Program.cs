var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<Warehouse>();
var app = builder.Build();

app.MapGet("/health", () => Results.Ok(new { status = "healthy", service = "stockroom" }));
app.MapGet("/api/stock", (Warehouse warehouse) => Results.Ok(warehouse.Stock()));
app.MapGet("/api/orders/{id:guid}", (Guid id, Warehouse warehouse) =>
    warehouse.Get(id) is { } order ? Results.Ok(order) : Results.NotFound());
app.MapPut("/api/orders/{id:guid}", (Guid id, OrderDraft draft, Warehouse warehouse) =>
{
    if (id == Guid.Empty || draft.Lines is null || draft.Lines.Count is < 1 or > 50 ||
        draft.Lines.Any(x => x is null || string.IsNullOrWhiteSpace(x.Sku) ||
            x.Sku.Trim().Length > 40 || x.Quantity is < 1 or > 10000))
        return Results.BadRequest(new { error = "Provide a non-empty order ID and 1–50 valid order lines." });
    var lines = draft.Lines.GroupBy(x => x.Sku.Trim().ToUpperInvariant())
        .Select(g => new OrderLine(g.Key, g.Sum(x => x.Quantity)))
        .OrderBy(x => x.Sku, StringComparer.Ordinal).ToArray();
    return warehouse.Reserve(id, lines);
});
app.MapPost("/api/orders/{id:guid}/fulfill", (Guid id, Warehouse warehouse) => warehouse.Transition(id, "fulfilled"));
app.MapPost("/api/orders/{id:guid}/cancel", (Guid id, Warehouse warehouse) => warehouse.Transition(id, "cancelled"));
app.Run();

public sealed record OrderLine(string Sku, int Quantity);
public sealed record OrderDraft(List<OrderLine> Lines);
public sealed record StockItem(string Sku, string Name, int OnHand, int Reserved)
{
    public int Available => OnHand - Reserved;
}
public sealed record Order(Guid Id, IReadOnlyList<OrderLine> Lines, string Status, DateTimeOffset CreatedAt);

public sealed class Warehouse
{
    private readonly object gate = new();
    private readonly Dictionary<string, StockItem> stock = new(StringComparer.Ordinal)
    {
        ["CABLE-USB"] = new("CABLE-USB", "USB-C cable", 100, 0),
        ["HUB-4P"] = new("HUB-4P", "Four-port hub", 30, 0),
        ["STAND-AL"] = new("STAND-AL", "Laptop stand", 12, 0)
    };
    private readonly Dictionary<Guid, Order> orders = new();

    public IReadOnlyList<StockItem> Stock()
    {
        lock (gate) return stock.Values.OrderBy(x => x.Sku).ToArray();
    }

    public Order? Get(Guid id)
    {
        lock (gate) return orders.GetValueOrDefault(id);
    }

    public IResult Reserve(Guid id, OrderLine[] lines)
    {
        lock (gate)
        {
            if (orders.TryGetValue(id, out var existing))
                return existing.Lines.SequenceEqual(lines)
                    ? Results.Ok(existing)
                    : Results.Conflict(new { error = "Order ID already exists with different line items." });
            // Validate every item before changing any stock.
            foreach (var line in lines)
            {
                if (!stock.TryGetValue(line.Sku, out var item))
                    return Results.BadRequest(new { error = "Unknown SKU.", line.Sku });
                if (line.Quantity > item.Available)
                    return Results.Conflict(new { error = "Insufficient available stock.", line.Sku, requested = line.Quantity, available = item.Available });
            }
            foreach (var line in lines)
            {
                var item = stock[line.Sku];
                stock[line.Sku] = item with { Reserved = item.Reserved + line.Quantity };
            }
            var order = new Order(id, lines, "reserved", DateTimeOffset.UtcNow);
            orders.Add(id, order);
            return Results.Created($"/api/orders/{id}", order);
        }
    }

    public IResult Transition(Guid id, string status)
    {
        lock (gate)
        {
            if (!orders.TryGetValue(id, out var order)) return Results.NotFound();
            if (order.Status == status) return Results.Ok(order);
            if (order.Status != "reserved")
                return Results.Conflict(new { error = $"An order in state '{order.Status}' cannot become '{status}'." });
            foreach (var line in order.Lines)
            {
                var item = stock[line.Sku];
                stock[line.Sku] = item with
                {
                    Reserved = item.Reserved - line.Quantity,
                    OnHand = item.OnHand - (status == "fulfilled" ? line.Quantity : 0)
                };
            }
            var updated = order with { Status = status };
            orders[id] = updated;
            return Results.Ok(updated);
        }
    }
}
