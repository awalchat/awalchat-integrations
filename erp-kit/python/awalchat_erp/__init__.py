"""AwalChat ERP kit — Python 3.10+, standard library only.

Same rules as the VB.NET / PHP / Node.js samples and the AI prompts; verified against ../examples/template-types.json.
"""
import hashlib
import hmac
import json
import re
import time
import urllib.error
import urllib.parse
import urllib.request
from datetime import date
from decimal import Decimal, InvalidOperation, ROUND_HALF_UP

__all__ = [
    "MappingError", "AwalChatClient", "build_template_request", "resolve_setting", "resolve_value", "format_value",
    "normalize_phone", "request_signature", "verify_webhook", "idempotency_key",
]


class MappingError(Exception):
    """A value of the template has no mapping or no value in the document: nothing is sent."""


def normalize_phone(raw):
    """International digits for the API: no +, no 00, no spaces; 8 to 15 digits, else None."""
    digits = re.sub(r"\D", "", str(raw or ""))
    if digits.startswith("00"):
        digits = digits[2:]
    return digits if 8 <= len(digits) <= 15 else None


def _number(text):
    try:
        return Decimal(text.replace(",", ""))
    except InvalidOperation:
        raise MappingError("Not a number: " + text)


def format_value(raw, spec):
    """format: text | money (+currency) | number (+decimals) | date (+pattern yyyy MM dd) | template (+pattern with {value})"""
    text = str(raw).strip()
    kind = spec.get("format", "text")
    if kind == "text":
        return text
    if kind == "money":
        amount = _number(text).quantize(Decimal("0.01"), rounding=ROUND_HALF_UP)
        return "{:,.2f}".format(amount) + (" " + spec["currency"] if spec.get("currency") else "")
    if kind == "number":
        decimals = int(spec.get("decimals", 0))
        amount = _number(text).quantize(Decimal(1).scaleb(-decimals), rounding=ROUND_HALF_UP)
        return "{:.{}f}".format(amount, decimals)
    if kind == "date":
        try:
            day = date.fromisoformat(text[:10])
        except ValueError:
            raise MappingError("Not a date: " + text)
        return (spec.get("pattern") or "yyyy-MM-dd").replace("yyyy", "%04d" % day.year) \
            .replace("MM", "%02d" % day.month).replace("dd", "%02d" % day.day)
    if kind == "template":
        return (spec.get("pattern") or "{value}").replace("{value}", text)
    raise MappingError("Unknown format: " + kind)


def resolve_value(spec, document):
    """source: field (ready field of the operation) | custom (user field) | fixed (constant)."""
    if not spec:
        raise MappingError("A value has no mapping.")
    source = spec.get("source", "field")
    if source == "fixed":
        raw = spec.get("value", "")
    elif source == "custom":
        raw = (document.get("custom") or {}).get(spec.get("key"))
    elif source == "field":
        raw = (document.get("fields") or {}).get(spec.get("key"))
    else:
        raise MappingError("Unknown source: " + source)
    if raw is None or str(raw).strip() == "":
        raise MappingError('No value for {} "{}" in document {}.'.format(source, spec.get("key"), document.get("id")))
    return format_value(raw, spec)


def resolve_setting(settings, operation, branch_id=None, recipient_type="customer"):
    """This operation's setting for the branch, else its general setting (no branch), else None (no_setting)."""
    candidates = [s for s in settings if s.get("is_enabled", True) and s["operation_code"] == operation
                  and s.get("recipient_type", "customer") == recipient_type]
    if branch_id:
        for setting in candidates:
            if setting.get("branch_id") == branch_id:
                return setting
    return next((s for s in candidates if not s.get("branch_id")), None)


def idempotency_key(operation, document_id, phone):
    """"{operation}-{document}-{phone}" (64 max): the same document to the same person sends once."""
    return "{}-{}-{}".format(operation, document_id, phone)[:64]


def _header(spec, document):
    kind = str(spec["type"]).upper()
    if kind == "TEXT":
        return {"type": "TEXT", "value": resolve_value(spec, document)}
    if kind in ("IMAGE", "VIDEO", "DOCUMENT"):
        header = {"type": kind}
        if spec.get("media") == "file":
            header["source"] = "file"  # + multipart header_media
        else:
            header["source"] = "url"
            header["value"] = resolve_value(spec, document)
        if spec.get("filename"):
            header["filename"] = resolve_value(spec["filename"], document)
        return header
    if kind == "LOCATION":
        loc = spec["location"]
        location = {"latitude": float(resolve_value(loc["latitude"], document)),
                    "longitude": float(resolve_value(loc["longitude"], document))}
        for key in ("name", "address"):
            if loc.get(key):
                location[key] = resolve_value(loc[key], document)
        return {"type": "LOCATION", "location": location}
    raise MappingError("Unknown header type: " + kind)


def build_template_request(template, setting, document):
    """The body of POST /v2/w/message/template for one document, from the saved setting of its operation."""
    mapping = setting.get("mapping") or {}
    variables = template.get("variables") or {}
    phone = normalize_phone(resolve_value((setting.get("recipient") or {}).get("phone"), document))
    if not phone:
        raise MappingError("The recipient phone of document {} is not a valid international number.".format(document.get("id")))

    request = {"template_name": template["name"], "language": template["language"], "phone": phone}
    if (setting.get("recipient") or {}).get("name"):
        request["name"] = resolve_value(setting["recipient"]["name"], document)
    request["phone_number_id"] = setting["phone_number_id"]
    if setting.get("delivery_mode"):
        request["delivery_mode"] = setting["delivery_mode"]
    request["uuid"] = idempotency_key(setting["operation_code"], document["id"], phone)

    built = {}
    if variables.get("header") and not mapping.get("header"):
        raise MappingError(template["name"] + ": the header needs a mapping.")
    if mapping.get("header"):
        built["header"] = _header(mapping["header"], document)

    named = str(template.get("parameter_format", "POSITIONAL")).upper() == "NAMED"
    body_vars = variables.get("body") or []
    if not named:
        body_vars = sorted(body_vars, key=lambda v: v.get("index", 0))  # numbered = bound by ORDER
    body = []
    for var in body_vars:
        key = var["name"] if named else var["index"]
        spec = next((s for s in mapping.get("body", []) if (s.get("name") if named else s.get("index")) == key), None)
        if spec is None:
            raise MappingError("{}: body variable {} has no mapping.".format(template["name"], key))
        body.append({("name" if named else "index"): key, "value": resolve_value(spec, document)})
    built["body"] = body

    authentication = str(template.get("category", "")).upper() == "AUTHENTICATION"
    buttons = []
    for var in variables.get("buttons") or []:
        kind = str(var["type"]).upper()
        if authentication and kind in ("URL", "COPY_CODE"):
            continue  # AwalChat fills the copy-code button from the body code
        spec = next((s for s in mapping.get("buttons", []) if str(s.get("type")).upper() == kind and s.get("index") == var["index"]), None)
        if kind in ("URL", "COPY_CODE"):
            if spec is None:
                raise MappingError("{}: button {} has no mapping.".format(template["name"], var["index"]))
            button = {"type": kind, "index": var["index"]}
            if var.get("name"):
                button["name"] = var["name"]  # NAMED templates: refused without the button's name
            button["value"] = resolve_value(spec, document)
            buttons.append(button)
        elif kind == "FLOW" and spec is not None:
            button = {"type": "FLOW", "index": var["index"]}
            if spec.get("data"):
                button["data"] = [{"name": d["name"], "value": resolve_value(d, document)} for d in spec["data"]]
            buttons.append(button)
    if buttons:
        built["buttons"] = buttons

    request["variables"] = built
    return request


def request_signature(domain, client_id, timestamp, secret):
    """X-Awal-Signature-256 = HMAC_SHA256("{domain}|{clientId}|{timestamp}", secret)."""
    return hmac.new(secret.encode(), "{}|{}|{}".format(domain, client_id, timestamp).encode(), hashlib.sha256).hexdigest()


def verify_webhook(secret, timestamp, raw_body, header, max_age_seconds=300):
    """X-Awal-Webhook-Signature = "v1=" + HMAC_SHA256(secret, timestamp + "." + rawBody); raw body as received."""
    if max_age_seconds and abs(time.time() - int(timestamp)) > max_age_seconds:
        return False
    body = raw_body if isinstance(raw_body, bytes) else raw_body.encode()
    expected = "v1=" + hmac.new(secret.encode(), str(timestamp).encode() + b"." + body, hashlib.sha256).hexdigest()
    return hmac.compare_digest(expected, str(header).strip())


class AwalChatClient:
    """AwalChat developer API client: api_key (recommended) or domain + client_id + hmac_secret
    (AwalChat > Settings > Integrations > API & webhooks; server side only). JSON requests; for the invoice PDF
    upload (multipart) use your HTTP library (e.g. requests) with the same headers()."""

    def __init__(self, api_key=None, domain=None, client_id=None, hmac_secret=None,
                 base_url="https://api.awalchat.com/api/developer", timeout=30, attempts=3):
        self.api_key, self.domain, self.client_id, self.hmac_secret = api_key, domain, client_id, hmac_secret
        self.base_url, self.timeout, self.attempts = base_url.rstrip("/"), timeout, attempts

    def headers(self):
        if self.api_key:
            return {"X-Awal-Api-Key": self.api_key}
        if not (self.domain and self.client_id and self.hmac_secret):
            raise ValueError("Set api_key, or domain + client_id + hmac_secret.")
        ts = str(int(time.time()))
        return {"X-Domain": self.domain, "X-Client-ID": self.client_id, "X-Timestamp": ts,
                "X-Awal-Signature-256": request_signature(self.domain, self.client_id, ts, self.hmac_secret)}

    def request(self, method, path, json_body=None):
        """Retries 429 / 409 / 5xx / network errors (1s, 2s, 4s). Returns (status, body)."""
        for attempt in range(1, self.attempts + 1):
            headers = {"Accept": "application/json", **self.headers()}
            data = None
            if json_body is not None:
                headers["Content-Type"] = "application/json"
                data = json.dumps(json_body, ensure_ascii=False).encode()
            req = urllib.request.Request(self.base_url + "/" + path.lstrip("/"), data=data, headers=headers, method=method)
            try:
                with urllib.request.urlopen(req, timeout=self.timeout) as response:
                    status, raw = response.status, response.read()
            except urllib.error.HTTPError as error:
                status, raw = error.code, error.read()
            except OSError as error:
                status, raw = 0, json.dumps({"status": False, "message": str(error)}).encode()
            try:
                body = json.loads(raw.decode() or "null")
            except ValueError:
                body = None
            if not (status == 0 or status in (409, 429) or status >= 500) or attempt == self.attempts:
                return status, body
            time.sleep(2 ** (attempt - 1))

    def _ok(self, answer):
        status, body = answer
        if not (200 <= status < 300) or not (body or {}).get("status"):
            raise RuntimeError("AwalChat {}: {}".format(status, (body or {}).get("message") or (body or {}).get("msg")))
        return body

    def whatsapp_numbers(self):
        """GET /accounts?platform=whatsapp"""
        return self._ok(self.request("GET", "accounts?platform=whatsapp"))["data"]

    def templates(self, phone_number_id=None):
        """GET /v2/templates — approved templates with account.name and lines[]."""
        query = "v2/templates?status=APPROVED&limit=-1"
        if phone_number_id:
            query += "&phone_number_id=" + urllib.parse.quote(phone_number_id)
        return self._ok(self.request("GET", query))["data"]

    def template(self, name, language):
        """GET /v2/templates/show — also lists a LOCATION header (the list shows it as null)."""
        query = "v2/templates/show?" + urllib.parse.urlencode({"name": name, "language": language})
        return self._ok(self.request("GET", query))["data"]

    def send_template(self, request):
        """POST /v2/w/message/template (the request's uuid makes a retry answer duplicate:true). Returns (status, body)."""
        return self.request("POST", "v2/w/message/template", request)

    def invoice_status(self, correlation_id):
        """GET /invoice-message/{correlation_id}"""
        return self.request("GET", "invoice-message/" + urllib.parse.quote(correlation_id))
