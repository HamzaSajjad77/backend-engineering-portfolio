using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<InvoiceStore>();
var app = builder.Build();

app.MapGet("/health", () => Results.Ok(new { status = "healthy", service = "invoice-gateway" }));
app.MapPost("/api/invoices", (HttpRequest http, InvoiceDraft draft, InvoiceStore store) =>
{
    var key = http.Headers["Idempotency-Key"].ToString().Trim();
    if (key.Length is < 1 or > 100)
        return Results.BadRequest(new { error = "Provide an Idempotency-Key between 1 and 100 characters." });
    if (draft.Customer is null || draft.Customer.Trim().Length is < 1 or > 120 ||
        draft.Currency is not ("USD" or "PKR" or "EUR") ||
        draft.Lines is null || draft.Lines.Count is < 1 or > 100 ||
        draft.Lines.Any(x => x is null || string.IsNullOrWhiteSpace(x.Description) ||
            x.Description.Length > 200 || x.Quantity is < 1 or > 10000 ||
            x.UnitPrice is <= 0 or > 1000000 || decimal.Round(x.UnitPrice, 2) != x.UnitPrice))
        return Results.BadRequest(new { error = "A customer, supported currency, and 1–100 valid line items are required (quantity 1–10000; positive unit price up to 1000000, at most 2 decimal places)." });

    var (invoice, replay, conflict) = store.Create(key, draft);
    if (conflict) return Results.Conflict(new { error = "Idempotency key was already used with a different invoice." });
    if (replay) return Results.Ok(invoice);
    return Results.Created($"/api/invoices/{invoice!.Id}", invoice);
});
app.MapGet("/api/invoices", (InvoiceStore store, int? page, int? pageSize) =>
{
    int p = page ?? 1, size = pageSize ?? 20;
    if (p is < 1 or > 100000 || size is < 1 or > 100)
        return Results.BadRequest(new { error = "Invalid page or pageSize (1–100)." });
    return Results.Ok(store.List(p, size));
});
app.MapGet("/api/invoices/{id:guid}", (Guid id, InvoiceStore store) =>
    store.Get(id) is { } invoice ? Results.Ok(invoice) : Results.NotFound());
app.MapPost("/api/invoices/{id:guid}/submit", (Guid id, InvoiceStore store) =>
    store.Submit(id) is { } invoice ? Results.Ok(invoice) : Results.NotFound());
app.MapGet("/api/invoices/{id:guid}/audit", (Guid id, InvoiceStore store) =>
    store.Get(id) is { } invoice ? Results.Ok(invoice.Audit) : Results.NotFound());
app.Run();

public sealed record InvoiceLine(string Description, int Quantity, decimal UnitPrice);
public sealed record InvoiceDraft(string Customer, string Currency, List<InvoiceLine> Lines);
public sealed record AuditEvent(DateTimeOffset At, string Event, string Detail);
public sealed record Invoice(Guid Id, string Customer, string Currency, IReadOnlyList<InvoiceLine> Lines,
    decimal Total, string Status, string? GatewayReference, DateTimeOffset CreatedAt, IReadOnlyList<AuditEvent> Audit);

public sealed class InvoiceStore
{
    private readonly object gate = new();
    private readonly Dictionary<Guid, Invoice> invoices = new();
    private readonly Dictionary<string, (string Payload, Guid Id)> keys = new(StringComparer.Ordinal);

    public (Invoice? Invoice, bool Replay, bool Conflict) Create(string key, InvoiceDraft draft)
    {
        var lines = draft.Lines.Select(x => x with { Description = x.Description.Trim() }).ToArray();
        var payload = JsonSerializer.Serialize(new { Customer = draft.Customer.Trim(), draft.Currency, Lines = lines });
        lock (gate)
        {
            if (keys.TryGetValue(key, out var existing))
                return existing.Payload == payload ? (invoices[existing.Id], true, false) : (null, false, true);
            var now = DateTimeOffset.UtcNow;
            var invoice = new Invoice(Guid.NewGuid(), draft.Customer.Trim(), draft.Currency, lines,
                lines.Sum(x => x.Quantity * x.UnitPrice), "draft", null, now,
                new[] { new AuditEvent(now, "created", "Invoice validated and stored.") });
            invoices.Add(invoice.Id, invoice);
            keys.Add(key, (payload, invoice.Id));
            return (invoice, false, false);
        }
    }

    public Invoice? Get(Guid id)
    {
        lock (gate) return invoices.GetValueOrDefault(id);
    }

    public object List(int page, int size)
    {
        lock (gate)
            return new { page, pageSize = size, total = invoices.Count,
                items = invoices.Values.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id)
                    .Skip((page - 1) * size).Take(size).ToArray() };
    }

    public Invoice? Submit(Guid id)
    {
        lock (gate)
        {
            if (!invoices.TryGetValue(id, out var invoice)) return null;
            if (invoice.Status != "draft") return invoice; // Retry never submits twice.
            // Deterministic synthetic gateway. No real tax authority or customer data.
            bool accepted = !invoice.Customer.Equals("DEMO-DECLINE", StringComparison.OrdinalIgnoreCase);
            string status = accepted ? "accepted" : "rejected";
            var audit = invoice.Audit.Append(new AuditEvent(DateTimeOffset.UtcNow,
                "submitted", accepted ? "Mock gateway accepted the invoice." : "Mock gateway rejected the invoice.")).ToArray();
            var result = invoice with
            {
                Status = status,
                GatewayReference = accepted ? $"SIM-{id:N}" : null,
                Audit = audit
            };
            invoices[id] = result;
            return result;
        }
    }
}
