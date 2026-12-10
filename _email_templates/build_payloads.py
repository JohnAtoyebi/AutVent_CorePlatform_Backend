import json
from pathlib import Path

base = Path(__file__).resolve().parent

templates = [
    {
        "alias": "staff-invite",
        "name": "Staff Invite",
        "subject": "You're invited to join on AutVent",
        "file": "staff-invite.html",
        "variables": [
            {"key": "fullName", "type": "string", "fallback_value": "there"},
            {"key": "organizationName", "type": "string", "fallback_value": "your team"},
            {"key": "inviteLink", "type": "string", "fallback_value": "https://autvent.com"},
            {"key": "year", "type": "number", "fallback_value": 2026},
        ],
    },
    {
        "alias": "merchant-credentials",
        "name": "Merchant Credentials",
        "subject": "Your AutVent merchant account is ready",
        "file": "merchant-credentials.html",
        "variables": [
            {"key": "fullName", "type": "string", "fallback_value": "there"},
            {"key": "businessName", "type": "string", "fallback_value": "your business"},
            {"key": "emailAddress", "type": "string", "fallback_value": "you@example.com"},
            {"key": "temporaryPassword", "type": "string", "fallback_value": "temporary"},
            {"key": "loginLink", "type": "string", "fallback_value": "https://autvent.com"},
            {"key": "year", "type": "number", "fallback_value": 2026},
        ],
    },
    {
        "alias": "operator-invite",
        "name": "Operator Invite",
        "subject": "You're invited to AutVent Admin",
        "file": "operator-invite.html",
        "variables": [
            {"key": "fullName", "type": "string", "fallback_value": "there"},
            {"key": "roleName", "type": "string", "fallback_value": "operator"},
            {"key": "emailAddress", "type": "string", "fallback_value": "you@example.com"},
            {"key": "temporaryPassword", "type": "string", "fallback_value": "temporary"},
            {"key": "loginLink", "type": "string", "fallback_value": "https://autvent.com/admin/login"},
            {"key": "year", "type": "number", "fallback_value": 2026},
        ],
    },
    {
        "alias": "edu-welcome",
        "name": "Edu Welcome",
        "subject": "Welcome to AutVent Edu",
        "file": "edu-welcome.html",
        "variables": [
            {"key": "fullName", "type": "string", "fallback_value": "there"},
            {"key": "heading", "type": "string", "fallback_value": "Welcome to AutVent Edu"},
            {"key": "introLine", "type": "string", "fallback_value": "Your free plan is ready."},
            {"key": "stepsHtml", "type": "string", "fallback_value": ""},
            {"key": "ctaLabel", "type": "string", "fallback_value": "Start practising"},
            {"key": "ctaLink", "type": "string", "fallback_value": "https://edu.autvent.com/home"},
            {"key": "year", "type": "number", "fallback_value": 2026},
        ],
    },
    {
        "alias": "edu-notice",
        "name": "Edu Notice",
        "subject": "AutVent Edu",
        "file": "edu-notice.html",
        "variables": [
            {"key": "fullName", "type": "string", "fallback_value": "there"},
            {"key": "eyebrow", "type": "string", "fallback_value": "AutVent Edu"},
            {"key": "heading", "type": "string", "fallback_value": "An update from AutVent Edu"},
            {"key": "introLine", "type": "string", "fallback_value": ""},
            {"key": "bodyHtml", "type": "string", "fallback_value": ""},
            {"key": "ctaLabel", "type": "string", "fallback_value": "Open AutVent Edu"},
            {"key": "ctaLink", "type": "string", "fallback_value": "https://edu.autvent.com/home"},
            {"key": "footerHtml", "type": "string", "fallback_value": ""},
            {"key": "year", "type": "number", "fallback_value": 2026},
        ],
    },
]

for t in templates:
    html = (base / t["file"]).read_text(encoding="utf-8")
    payload = {
        "name": t["name"],
        "alias": t["alias"],
        "from": "AutVent <hello@autvent.com>",
        "subject": t["subject"],
        "html": html,
        "variables": t["variables"],
    }
    out = base / f"{t['alias']}.payload.json"
    out.write_text(json.dumps(payload, ensure_ascii=False), encoding="utf-8")
    print(f"wrote {out.name} bytes={out.stat().st_size}")
