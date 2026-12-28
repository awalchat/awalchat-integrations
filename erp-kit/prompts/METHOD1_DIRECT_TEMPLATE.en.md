# Prompt: connect an ERP to AwalChat to send WhatsApp templates (method 1: direct template send)

> Copy everything below this line and give it to the AI assistant working on your ERP's code.

---

You are a senior software engineer building a production feature inside an existing ERP: **send WhatsApp templates to customers and employees through AwalChat** on accounting and admin operations. Follow this specification exactly; do not invent fields or endpoints.

## 0. Before writing code
Ask me, then show a short plan and wait for my approval: (1) the ERP's language/framework and database; (2) the operations to send from (sales invoice, receipt voucher, payment voucher, return, employee notice, …); (3) whether there are branches and where a document's branch is; (4) where each document is saved/approved in code (where the send is called); (5) where customer and employee mobiles are stored.

## 1. Goal and core principle (important)
**Every operation has its own setting** (template + sending number + variable mapping): the sales invoice its own template, the receipt voucher its own, the payment voucher its own, the return its own, employee notices their own. Each **branch** may have its own setting for the same operation, and each **recipient type** (customer / employee) its own. Setting key = (operation, branch or "all branches", recipient type), unique.

**At send time:** the operation's setting for this branch if it exists and is enabled → else the operation's general setting (no branch) → else send nothing and log `no_setting`.

## 2. AwalChat API (contract)
- Base URL `https://api.awalchat.com/api/developer`. JSON answers with `status` (true/false).
- **Authentication — both accepted** (values from AwalChat > Settings > Data & developers > API keys (New key > Connect my system through the API); store encrypted, server side only, never logged):
  - **API key (recommended):** `X-Awal-Api-Key: awk_...` with scopes `templates:read`, `messages:send`, `accounts:read`.
  - **HMAC signing key:** `X-Client-ID`, `X-Domain`, `X-Timestamp` (unix seconds), `X-Awal-Signature-256` = hex(`HMAC_SHA256("{domain}|{clientId}|{timestamp}", secret)`). Full access; revoking it stops everything built on it.
- Limits: 120 reads and 300 sends per minute per workspace (over = 429).

| Need | Endpoint |
|---|---|
| WhatsApp numbers | `GET /accounts?platform=whatsapp` → `data[]`: `phone_number_id`, `phone`, `name`, `is_default`, `status` |
| Approved templates with account and numbers | `GET /v2/templates?status=APPROVED&limit=-1` (optional `&phone_number_id=` = that number's templates only) |
| One template, complete | `GET /v2/templates/show?name=&language=` |
| Send | `POST /v2/w/message/template` (JSON) |

### 2.1 A listed template
```json
{
  "name": "sales_invoice_pdf", "language": "ar", "status": "APPROVED", "category": "UTILITY",
  "parameter_format": "POSITIONAL", "variable_count": 4,
  "message_text": "Dear {{1}}, attached is invoice {{2}} totalling {{3}}.",
  "variables": {
    "header": { "type": "DOCUMENT", "value": "", "data_type": "media", "example": "https://..." },
    "body": [ { "index": 1, "value": "", "data_type": "string", "example": "Ahmed" }, ... ],
    "buttons": []
  },
  "account": { "name": "Elite Trading Co." },
  "lines": [ { "phone_number_id": "…", "phone": "+966 5X XXX 0001", "name": "Sales line", "is_default": true } ]
}
```
- `account.name` = the WhatsApp account the template is approved on. **Always show it next to the template.**
- `lines` = numbers that can send it. **Empty = this workspace cannot send it.**
- `parameter_format`: `POSITIONAL` (`{{1}}`) or `NAMED` (`{{customer_name}}`).
- An `AUTHENTICATION` template lists one variable (the code) and `authentication.otp_button = "auto"`.

## 3. Phase A — setting screen (inside the ERP, for the admin)
1. **Settings list:** operation, branch, recipient, template, account, number, status; new / edit / enable-disable / delete.
2. **Setting editor:**
   1. Pick operation, branch (or "all branches") and recipient type.
   2. "Fetch templates" calls `GET /v2/templates`; the picker shows `name — language — account (numbers)`, with a filter by account.
   3. On pick: call `GET /v2/templates/show` (completes what the list leaves out, e.g. a location header); show the account; the sending-number list = this template's `lines` **only** (default `is_default`).
   4. **Generate one row per value the template needs:** text header; image/video/document header (https link or file; a document also "file name shown"); location header (latitude, longitude, optional name and address); each body variable; a link button with a variable ("link suffix"); a coupon button (`COPY_CODE` in a marketing template); Flow `data` fields (optional). Static buttons (quick reply, call, static link) need nothing. **Authentication template: one row only, the code — no button row.** Plus: recipient phone and (optional) name.
   5. **Each row has three sources:** **ready field** of the operation (customer name, invoice number, total…), **custom field** added by the user (section 5), or **fixed value** — and a format: `text` | `money` (+ currency → `1,500.00 SAR`) | `number` (+ decimals) | `date` (+ pattern `dd/MM/yyyy`) | `template` (pattern with `{value}`, e.g. `Invoice-{value}.pdf`).
   6. "Preview" with a real document (rendered text + request), "Test send" to a test number, "Save".
3. **The mapping lists change with the operation:** invoice fields differ from voucher fields; employee fields (name, mobile) differ from customer fields.

### 3.1 Suggested tables
| Table | Columns |
|---|---|
| `AwalChatTemplateSettings` | operation, branch (NULL = all), recipient type, enabled, `template_name`, `language`, category, `parameter_format`, account name, `phone_number_id`, line phone, `delivery_mode`, `RecipientJson`, `MappingJson`, template snapshot. **Unique (operation, branch, recipient)** |
| `AwalChatCustomFields` | key, label, operation (NULL = all), source kind, source path, format, pattern |
| `AwalChatSendLog` | operation, document, branch, recipient phone, setting, `uuid`, status (`pending`/`sent`/`duplicate`/`failed`/`skipped`), HTTP, `wamid`, error code/message, attempts. **Unique (operation, document, phone)** |
| Operations and their ready fields | extendable by the admin |

### 3.2 Saved setting (JSON)
```json
{
  "recipient": { "phone": {"source":"field","key":"customer_phone"}, "name": {"source":"field","key":"customer_name"} },
  "mapping": {
    "header": { "type":"DOCUMENT", "media":"url", "source":"field", "key":"invoice_pdf_url",
                "filename": {"source":"field","key":"invoice_number","format":"template","pattern":"Invoice-{value}.pdf"} },
    "body": [
      {"index":1, "source":"field",  "key":"customer_name"},
      {"index":2, "source":"custom", "key":"contract_no"},
      {"index":3, "source":"field",  "key":"invoice_total", "format":"money", "currency":"SAR"}
    ],
    "buttons": [ {"type":"URL", "index":0, "source":"fixed", "value":"pay-123"} ]
  }
}
```
Named template: `body` items carry `name` instead of `index`. Location: `{"type":"LOCATION","location":{"latitude":spec,"longitude":spec,"name":spec,"address":spec}}`. Flow: `{"type":"FLOW","index":0,"data":[{"name":"visit_ref", ...spec}]}`.

## 4. Phase B — send (every document)
One entry point called after a document is saved: `Send(operation, documentId, branchId, recipientType)`:
1. pick the setting (section 1); 2. read the document (ready fields + custom fields); 3. build the request (4.1) — a missing value = no send, log `failed` (`mapping`); 4. if the log already has `sent` for this document and phone: do not send; 5. log `pending`, send, update the log; 6. **run the send outside the save transaction** (queue / background job) so saving never waits or fails on the network.

### 4.1 Building the request — rules
```json
{
  "template_name": "sales_invoice_pdf",
  "language": "ar",
  "phone": "9665XXXXXXXX",
  "name": "Sara",
  "phone_number_id": "<from the setting>",
  "uuid": "sales_invoice-INV-1001-9665XXXXXXXX",
  "variables": {
    "header": { "type": "DOCUMENT", "source": "url", "value": "https://erp.example.com/files/INV-1001.pdf", "filename": "Invoice-INV-1001.pdf" },
    "body": [ {"index":1,"value":"Sara"}, {"index":2,"value":"INV-1001"}, {"index":3,"value":"2,300.00 SAR"} ]
  }
}
```
1. **Send the `variables` object only**; it is required even when empty: `{"body": []}`.
2. `phone`: international digits only (no `+`, `00` or spaces), 8–15 digits.
3. `phone_number_id`: a number of the template account's `lines`. Another workspace's number = 422 `unknown_phone_number_id`.
4. **`uuid` = `{operation}-{document}-{phone}`** (max 64). The same uuid never sends twice within 24 h: the answer is `duplicate: true`; while the first is in flight, 409 `conflict`. Always retry with the same uuid.
5. **Numbered variables:** `[{"index":n,"value":...}]` **sorted 1, 2, 3** — order is what counts.
6. **Named variables:** `[{"name":...,"value":...}]`, every name required, no `index`.
7. **Header:** text `{"type":"TEXT","value"}`; media by link `{"type":"IMAGE|VIDEO|DOCUMENT","source":"url","value","filename"?}`; file `{"type":"...","source":"file"}` + a multipart request with the file in `header_media` and `variables` as JSON text; location `{"type":"LOCATION","location":{"latitude":24.7,"longitude":46.6,"name"?,"address"?}}` (numbers). Limits: image JPEG/PNG ≤5MB, video MP4 ≤16MB, PDF ≤100MB.
8. **Buttons** (only those needing a value): link `{"type":"URL","index":<position from 0>,"value":"<suffix only>"}` — **in a named template add `"name"` as listed** (otherwise refused); coupon `{"type":"COPY_CODE","index","value"}` ≤20 chars; Flow (optional) `{"type":"FLOW","index","data":[{"name","value"}]}`.
9. **Authentication template:** send the code once in `body`. **Send no button** — AwalChat puts the code in the copy button.
10. `delivery_mode: "direct_send"` (optional) for `UTILITY` and `AUTHENTICATION` only; saved in the setting.
11. Carousel, limited-time offer and catalog templates are not supported by this send: do not offer them (or show them disabled).

### 4.2 Answers and errors
| Answer | Meaning | ERP action |
|---|---|---|
| 200 `{status:true, message:{messageId:"wamid..."}}` | sent | `sent` + `wamid` |
| 200 `{status:true, duplicate:true, correlation_id, message.messageId}` | already sent with this uuid | `duplicate`, nothing sent |
| 409 `code: conflict` | first request still in flight | retry in seconds with the same uuid |
| 422 `code: unknown_phone_number_id` | number not in the workspace | `failed`, admin fixes the setting |
| 422 `errors.template` / `errors.language` / `errors.variables...` | template deleted/changed or values missing | `failed` + "map the setting again" alert; no automatic retry |
| 401 `key_invalid` / 403 `scope_missing` / 403 `legacy_key_revoked` | key problem | `failed` + admin alert |
| 429 / 5xx / network | temporary | retry with backoff (1, 2, 4 s) **with the same uuid** |

## 5. Custom fields (required)
Added by the user on their own screen and shown at once in the mapping lists: key (`contract_no`), label, operation (or all), source, format. Source: `column` (a field of the document data) | `sql` (a SELECT returning one value with parameters from document fields — written by the ERP admin, **always run with parameters, never by string concatenation**) | `fixed`.

## 6. Security and quality
- The key stays on the server, encrypted; never send from the user's browser.
- Do not log the key or full request bodies with customer numbers in general application logs.
- Live tests to your own numbers only.
- Optional delivery webhook: `message.status_changed` (`sent|delivered|read|failed`), signed `X-Awal-Webhook-Signature: v1=` + hex(`HMAC_SHA256(secret, timestamp + "." + rawBody)`); verify on the raw body, drop repeats by `X-Awal-Webhook-Id`.

## 7. Acceptance tests (all must pass)
1. "Fetch templates" shows each template with its account and numbers; the sending-number list offers only the template account's numbers.
2. Settings for the sales invoice, the receipt voucher and the employee notice each use their own template, independently.
3. A Jeddah-branch setting + a general invoice setting: a Jeddah invoice uses Jeddah's, a Dammam invoice the general one, an operation without a setting = `skipped/no_setting`.
4. Authentication template: one row on the screen; the request carries the code once, no buttons.
5. Named template with a link button: the request carries the button `name` and is accepted.
6. Document header: the request carries the formatted `filename`.
7. An `sql` custom field shows in the mapping and its value is read at send time.
8. Saving the same document twice = one message; a network cut during a send and a retry = one message (`duplicate`).
9. A template deleted in WhatsApp: `failed` with a "map again" alert; the ERP keeps working.
10. The 15 types of the reference file build requests identical to their `expected_request`.

## 8. References
- Every template type (template, fields, setting, document, expected request): `https://docs.awalchat.com/erp-kit/examples/template-types.json`
- Postman collection: `https://docs.awalchat.com/erp-kit/postman/awalchat-erp-kit.postman_collection.json`
- Complete VB.NET sample: `https://docs.awalchat.com/erp-kit/awalchat-erp-kit-vbnet.zip`
- Docs: `https://docs.awalchat.com/en/docs/api/erp-kit`
