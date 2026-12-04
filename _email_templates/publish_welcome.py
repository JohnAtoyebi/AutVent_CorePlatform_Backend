import json
import urllib.error
import urllib.request
from pathlib import Path

root = Path(__file__).resolve().parents[1]
settings = json.loads(
    (root / "AutVent.CorePlatform.Api" / "appsettings.Development.json").read_text(encoding="utf-8")
)
api_key = settings["Email"]["Resend"]["ApiKey"]
html = (Path(__file__).resolve().parent / "welcome-email.html").read_text(encoding="utf-8")

payload = {
    "name": "Welcome Email",
    "alias": "welcome-email",
    "from": "AutVent <hello@autvent.com>",
    "subject": "Welcome to AutVent",
    "html": html,
    "variables": [
        {"key": "fullName", "type": "string", "fallback_value": "there"},
        {"key": "businessName", "type": "string", "fallback_value": "your organization"},
        {"key": "year", "type": "number", "fallback_value": 2026},
    ],
}


def request(method: str, path: str, body: dict | None = None):
    data = None if body is None else json.dumps(body).encode("utf-8")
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
            raw = resp.read().decode("utf-8")
            return resp.status, json.loads(raw) if raw else {}
    except urllib.error.HTTPError as exc:
        err = exc.read().decode("utf-8", errors="replace")
        raise RuntimeError(f"{method} {path} -> {exc.code}: {err}") from exc


_, listing = request("GET", "/templates")
existing = next((t for t in listing.get("data", []) if t.get("alias") == "welcome-email"), None)
if not existing:
    raise RuntimeError("welcome-email template not found")

print(f"Updating {existing['id']}...")
request("PATCH", f"/templates/{existing['id']}", payload)
print("Publishing...")
request("POST", f"/templates/{existing['id']}/publish", {})
_, updated = request("GET", f"/templates/{existing['id']}")
print("status:", updated.get("status"))
print("subject:", updated.get("subject"))
print("alias:", updated.get("alias"))
print("ok")
