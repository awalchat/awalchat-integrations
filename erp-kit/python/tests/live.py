"""Read-only check against a real AwalChat (sends nothing): python tests/live.py
Values from the environment: AWALCHAT_BASE_URL, and AWALCHAT_API_KEY or AWALCHAT_DOMAIN + AWALCHAT_CLIENT_ID + AWALCHAT_HMAC_SECRET."""
import os
import pathlib
import sys

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1]))
from awalchat_erp import AwalChatClient  # noqa: E402

client = AwalChatClient(
    api_key=os.environ.get("AWALCHAT_API_KEY"), domain=os.environ.get("AWALCHAT_DOMAIN"),
    client_id=os.environ.get("AWALCHAT_CLIENT_ID"), hmac_secret=os.environ.get("AWALCHAT_HMAC_SECRET"),
    base_url=os.environ.get("AWALCHAT_BASE_URL") or "https://api.awalchat.com/api/developer",
)
failed = 0


def check(name, ok):
    global failed
    failed += 0 if ok else 1
    print(("PASS  " if ok else "FAIL  ") + name)


check("live: WhatsApp numbers", len(client.whatsapp_numbers()) > 0)
templates = client.templates()
sendable = [t for t in templates if t.get("lines")]
check("live: templates with account and numbers", len(templates) > 0)
print("      {} approved, {} sendable".format(len(templates), len(sendable)))
if sendable:
    first = sendable[0]
    check("live: show", client.template(first["name"], first["language"])["name"] == first["name"])
status, body = client.request("GET", "v2/templates?phone_number_id=000000000")
check("live: foreign number refused", status == 422 and (body or {}).get("code") == "unknown_phone_number_id")
sys.exit(1 if failed else 0)
