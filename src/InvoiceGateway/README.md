# Invoice Gateway API

An original, in-memory .NET 8 API that validates invoice drafts, calculates line totals, deduplicates creation requests, and makes submission safe to retry. Its gateway is purely simulated: customer `DEMO-DECLINE` causes rejection; all other valid drafts are accepted.

## Run
```sh
dotnet run --project src/InvoiceGateway --urls http://localhost:5081
```

## Endpoint contract

| Method | Path | Behavior |
|---|---|---|
| GET | /health | Liveness |
| POST | /api/invoices | Validate and create (201); retry identical key/payload (200); conflicting payload (409) |
| GET | /api/invoices?page=1&pageSize=20 | Paginated invoices |
| GET | /api/invoices/{id} | Detail and current state |
| POST | /api/invoices/{id}/submit | Transition draft to accepted/rejected; stable on repeat |
| GET | /api/invoices/{id}/audit | Creation and submission history |

Example (replace UUID with returned ID):

```sh
curl -i http://localhost:5081/api/invoices \
  -H 'Content-Type: application/json' \
  -H 'Idempotency-Key: invoice-001' \
  -d '{"customer":"Demo Studio","currency":"USD","lines":[{"description":"API support","quantity":3,"unitPrice":49.50}]}'

curl -X POST http://localhost:5081/api/invoices/<UUID>/submit
curl http://localhost:5081/api/invoices/<UUID>/audit
```

Expected total: 148.50 USD. A reused idempotency key with a different normalized payload returns 409. Retrying a submission returns the initial terminal outcome without reprocessing.

### State model

`draft -> accepted | rejected`. Terminal outcomes are immutable. Access to invoices and idempotency keys is protected by one lock. A real gateway integration would require persistent storage plus an outbox or equivalent mechanism to handle ambiguous network failures and prevent duplicate remote submissions.

### Limitations

No live invoicing authority, tax or regulatory compliance, authentication, or persistent storage. Synthetic data only. Developed as an independent AI-assisted portfolio sample.
