# Stockroom — Inventory Reservation API

An original .NET 8 sample for reservation, cancellation and fulfillment workflows. The data model separates on-hand, reserved and available inventory. A single lock protects all stock and order mutations, so simultaneous requests cannot oversell seed inventory in this single process.

## Run

```sh
dotnet run --project src/Stockroom --urls http://localhost:5082
```

## Endpoint contract

| Method | Path | Behavior |
|---|---|---|
| GET | /health | Liveness |
| GET | /api/stock | On-hand, reserved and available per SKU |
| PUT | /api/orders/{id} | Reserve all requested stock (201), idempotent retry (200), insufficient stock or different payload (409) |
| GET | /api/orders/{id} | Order details |
| POST | /api/orders/{id}/fulfill | Reduce on-hand and reserved stock |
| POST | /api/orders/{id}/cancel | Release reservation without reducing on-hand |

Example:

```sh
curl http://localhost:5082/api/stock

curl -i -X PUT http://localhost:5082/api/orders/4bcdc7e1-52fb-4601-9f06-f26722a8c671 \
  -H 'Content-Type: application/json' \
  -d '{"lines":[{"sku":"CABLE-USB","quantity":5},{"sku":"HUB-4P","quantity":2}]}'

curl -X POST http://localhost:5082/api/orders/4bcdc7e1-52fb-4601-9f06-f26722a8c671/fulfill
curl http://localhost:5082/api/stock
```

All lines are normalized, grouped, and validated before any stock is changed. Repeating the same normalized order is safe. A cancellation or fulfillment can be retried but cannot be reversed.

### State model

`reserved -> fulfilled | cancelled`. Invariant: 0 <= reserved <= on-hand; available = on-hand - reserved.

### Limitations

In-memory single-instance state; no authentication, database, expiry/automatic release or live warehouse integration. Multi-instance implementation requires transactional persistence and database constraints. Synthetic data only. Developed as an independent AI-assisted portfolio sample.
