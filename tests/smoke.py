"""Launch a fresh ASP.NET Core process and exercise HTTP contracts. No external dependencies."""
import argparse
import concurrent.futures
import json
import pathlib
import socket
import subprocess
import time
import urllib.error
import urllib.request
import uuid

parser = argparse.ArgumentParser()
parser.add_argument("service", choices=["InvoiceGateway", "Stockroom"])
parser.add_argument("--configuration", default="Debug")
args = parser.parse_args()
root = pathlib.Path(__file__).resolve().parents[1]
with socket.socket() as s:
    s.bind(("127.0.0.1", 0))
    port = s.getsockname()[1]
base = f"http://127.0.0.1:{port}"

def call(method, path, data=None, headers=None):
    hdrs = {"Content-Type": "application/json", **(headers or {})}
    body = None if data is None else json.dumps(data).encode()
    request = urllib.request.Request(base + path, body, hdrs, method=method)
    try:
        with urllib.request.urlopen(request, timeout=5) as response:
            raw = response.read()
            return response.status, json.loads(raw) if raw else None
    except urllib.error.HTTPError as exc:
        raw = exc.read()
        return exc.code, json.loads(raw) if raw else None

def invoice_tests():
    draft = {"customer": "Demo Studio", "currency": "USD", "lines": [{"description": "API support", "quantity": 3, "unitPrice": 49.50}]}
    assert call("POST", "/api/invoices", draft)[0] == 400
    invalid = {**draft, "lines": [{"description": "Test", "quantity": 0, "unitPrice": 10}]}
    assert call("POST", "/api/invoices", invalid, {"Idempotency-Key": "invalid"})[0] == 400
    headers = {"Idempotency-Key": "invoice-001"}
    code, invoice = call("POST", "/api/invoices", draft, headers)
    assert code == 201 and invoice["total"] == 148.5 and invoice["status"] == "draft"
    path = "/api/invoices/" + invoice["id"]
    code, retry = call("POST", "/api/invoices", draft, headers)
    assert code == 200 and retry["id"] == invoice["id"]
    assert call("POST", "/api/invoices", {**draft, "customer": "Different"}, headers)[0] == 409
    code, accepted = call("POST", path + "/submit")
    assert code == 200 and accepted["status"] == "accepted" and accepted["gatewayReference"].startswith("SIM-")
    assert call("POST", path + "/submit")[1] == accepted
    assert len(call("GET", path + "/audit")[1]) == 2
    decline = call("POST", "/api/invoices", {**draft, "customer": "DEMO-DECLINE"}, {"Idempotency-Key": "decline"})[1]
    assert call("POST", "/api/invoices/" + decline["id"] + "/submit")[1]["status"] == "rejected"
    assert call("GET", "/api/invoices?pageSize=1")[1]["total"] == 2
    print("PASS: invoice validation, total, idempotency, conflict, gateway lifecycle, audit, pagination")

def stock_tests():
    def stocks():
        return {item["sku"]: item for item in call("GET", "/api/stock")[1]}
    def order(lines, ident=None):
        path = "/api/orders/" + (ident or str(uuid.uuid4()))
        return path, call("PUT", path, {"lines": lines})
    def line(sku, n):
        return {"sku": sku, "quantity": n}
    original = stocks()
    _, rejected = order([line("CABLE-USB", 2), line("STAND-AL", 13)])
    assert rejected[0] == 409 and stocks() == original
    path, (code, result) = order([line("CABLE-USB", 2), line("CABLE-USB", 3), line("HUB-4P", 2)])
    assert code == 201 and stocks()["CABLE-USB"]["reserved"] == 5
    assert call("PUT", path, {"lines": [line("HUB-4P", 2), line("CABLE-USB", 5)]})[0] == 200
    assert call("PUT", path, {"lines": [line("HUB-4P", 1)]})[0] == 409
    assert call("POST", path + "/cancel")[0] == 200
    assert call("POST", path + "/cancel")[0] == 200
    assert stocks() == original and call("POST", path + "/fulfill")[0] == 409
    path, (code, _) = order([line("HUB-4P", 4)])
    assert code == 201
    assert call("POST", path + "/fulfill")[0] == 200
    assert call("POST", path + "/fulfill")[0] == 200
    assert stocks()["HUB-4P"]["onHand"] == 26 and stocks()["HUB-4P"]["reserved"] == 0
    with concurrent.futures.ThreadPoolExecutor(max_workers=8) as executor:
        responses = list(executor.map(lambda _: order([line("STAND-AL", 3)])[1][0], range(8)))
    assert responses.count(201) == 4 and responses.count(409) == 4
    assert stocks()["STAND-AL"]["available"] == 0
    print("PASS: atomic rejection, duplicate-line normalization, retries, cancellation, fulfillment, concurrent oversell prevention")

assembly = root / "src" / args.service / "bin" / args.configuration / "net8.0" / (args.service + ".dll")
command = ["dotnet", str(assembly), "--urls", base]
with subprocess.Popen(command) as proc:
    try:
        for _ in range(120):
            try:
                if call("GET", "/health")[0] == 200:
                    break
            except (OSError, urllib.error.URLError):
                pass
            if proc.poll() is not None:
                raise RuntimeError("API exited during startup")
            time.sleep(.25)
        else:
            raise RuntimeError("API did not become healthy")
        (invoice_tests if args.service == "InvoiceGateway" else stock_tests)()
    finally:
        proc.terminate()
        try:
            proc.wait(timeout=10)
        except subprocess.TimeoutExpired:
            proc.kill()
