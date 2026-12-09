import json
import urllib.error
import urllib.request
from pathlib import Path

root = Path(__file__).resolve().parents[1]
settings = json.loads(
    (root / "AutVent.CorePlatform.Api" / "appsettings.Development.json").read_text(encoding="utf-8")
)
api_key = settings["Email"]["Resend"]["ApiKey"]
base = Path(__file__).resolve().parent

templates = [
    ("staff-invite", "team-invitation"),  # rename existing published draft if present
    ("merchant-credentials", None),
    ("operator-invite", None),
    ("edu-welcome", None),
    ("edu-notice", None),
]


def request(method: str, path: str, payload: dict | None = None):
    data = None if payload is None else json.dumps(payload).encode("utf-8")
    req = urllib.request.Request(
        f"https://api.resend.com{path}",
        data=data,
        method=method,
        headers={
            "Authorization": f"Bearer {api_key}",
            "Content-Type": "application/json",
            "User-Agent": "AutVent-TemplatePublisher/1.0",
        },
    )
    try:
        with urllib.request.urlopen(req) as resp:
            body = resp.read().decode("utf-8")
            return resp.status, json.loads(body) if body else {}
    except urllib.error.HTTPError as exc:
        err = exc.read().decode("utf-8", errors="replace")
        raise RuntimeError(f"{method} {path} -> {exc.code}: {err}") from exc


# discover existing aliases
_, listing = request("GET", "/templates")
by_alias = {item["alias"]: item for item in listing.get("data", [])}

for alias, preferred_existing in templates:
    payload = json.loads((base / f"{alias}.payload.json").read_text(encoding="utf-8"))
    existing = by_alias.get(alias) or (by_alias.get(preferred_existing) if preferred_existing else None)

    if existing:
        print(f"Updating {existing['alias']} -> {alias}")
        _, updated = request("PATCH", f"/templates/{existing['id']}", payload)
        template_id = updated.get("id", existing["id"])
    else:
        print(f"Creating {alias}")
        _, created = request("POST", "/templates", payload)
        template_id = created["id"]

    print(f"Publishing {alias} ({template_id})")
    request("POST", f"/templates/{template_id}/publish", {})

_, listing = request("GET", "/templates")
for item in listing.get("data", []):
    print(f"{item['alias']:28} {item['name']:24} {item['status']}")
