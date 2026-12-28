# Prompt: connect an ERP to AwalChat through the invoice path (method 2)

> Copy everything below this line and give it to the AI assistant working on your ERP's code.

---

You are a senior software engineer building a production feature inside an existing ERP: **send WhatsApp notifications for documents (invoices, vouchers, returns, employee notices) through AwalChat's invoice path**. Follow this specification exactly; do not invent fields.

## 0. Before writing code
Ask me, then show a short plan and wait for my approval: (1) language and database; (2) the operations; (3) branches; (4) where each document is saved/approved in code; (5) whether the ERP produces a PDF for the document and where it is stored.

## 1. The idea
Here **the template, the sending number and the variable mapping live in AwalChat** (Settings > Integrations > ERP & invoices); the ERP sends only the document data.

**One setting per operation:** the admin creates one AwalChat setting per operation — the sales invoice its own template, the receipt voucher its own, the payment voucher its own, the return its own, employee notices their own — and may create one for a branch. Each setting has an `integration_uuid`. **The ERP keeps each (operation, branch) → `integration_uuid`** in `AwalChatInvoiceRoutes(OperationCode, BranchId NULL = all branches, IntegrationUuid)`, unique on (operation, branch).

**At send time:** the branch row → else the operation's general row → else nothing is sent (`no_setting`).

## 2. Contract
- Base URL `https://api.awalchat.com/api/developer`.
- **Authentication — both accepted** (AwalChat > Settings > Data & developers > API keys (New key > Connect my system through the API)): API key `X-Awal-Api-Key: awk_...` with scope `invoices:send`, or the HMAC signing key (`X-Client-ID`, `X-Domain`, `X-Timestamp`, `X-Awal-Signature-256` = hex(`HMAC_SHA256("{domain}|{clientId}|{timestamp}", secret)`)).
- **Send:** `POST /invoice-message`, multipart/form-data, every field a string:

| Field | Meaning |
|---|---|
| `integration_uuid` | the operation's setting in AwalChat (required in this design) |
| `phone` | recipient mobile, international digits 8–15, no + or 00 |
| `name` | customer or employee name |
| `invoice_number` | document number — **also the duplicate key** |
| `price` | formatted amount text, e.g. `2,300.00 SAR` |
| `invoice_date` | date |
| `message_text`, `points`, `payment_method`, `branch_ref` | extra fields, used when the setting maps them |
| `header_media` | PDF file (multipart). **There is no PDF-link field** |
| `file_name` | file name shown |

- **Fixed fields only** — no custom fields in this method. If the customer needs custom fields, method 1 (direct template send) fits; an extra value can go in an available field the admin maps (e.g. `message_text`).

## 3. Answers
| Answer | Meaning | ERP action |
|---|---|---|
| 200 `{status:true, queued:false, state:"sent", correlation_id, response.messages[0].id}` | sent | `sent` |
| 200 `{status:true, queued:true, state:"queued", correlation_id}` | queued | `pending`, then poll the state |
| 200 `{status:true, duplicate:true, correlation_id (of the first), state}` | same phone + document number + template within 24 h | `duplicate`, nothing sent |
| 200 `{status:false, msg}` | setting disabled or not connected | `failed` + alert |
| 402 `quota_exceeded` | invoice message balance used up | `failed` + admin alert |
| 422 `code`: `invalid_phone`, `template_not_approved`, `template_params_mismatch`, `invalid_attachment`, `invalid_request`, `unknown_phone_number_id` | refused before sending | `failed`, no automatic retry |
| 429 / 500 / 503 / network | temporary | retry with backoff; duplicates are protected by the document number |

**State:** `GET /invoice-message/{correlation_id}` → `data.state` (`received|refused|queued|sending|sent|delivered|read|failed`), `refusal_code`, `wamid`, `error_code`, `error_message`, times. Kept 90 days.
**Webhook (optional):** `invoice.failed` with the same fields; signature `X-Awal-Webhook-Signature: v1=` + hex(`HMAC_SHA256(secret, timestamp + "." + rawBody)`).

## 4. What to build
1. An "Invoice routes" screen: an `integration_uuid` per operation (and optional branch), with a "Test send" to a test number.
2. One entry point after saving a document: `SendInvoice(operation, documentId, branchId)`: pick the `integration_uuid` → read the document and mobile → fields + PDF → send → log the result in `AwalChatSendLog` (unique operation + document + phone) with `correlation_id`.
3. Send outside the save transaction (queue / background job).
4. A periodic job or button refreshing `pending` rows from the state endpoint.
5. The key on the server only, encrypted; full customer numbers not in general application logs.

## 5. Acceptance tests
1. A sales invoice, a receipt voucher and an employee notice each arrive with their AwalChat setting's template.
2. A branch with its own route uses it; a branch without one uses the general route; an operation without a route = `skipped/no_setting`.
3. Sending the same document twice = one message (`duplicate`).
4. An invoice with a PDF arrives with the attachment and file name.
5. A wrong mobile = `failed/invalid_phone` without stopping the ERP.
6. A `queued` state becomes `sent` or `failed` after refresh.

## 6. References
- Postman: `https://docs.awalchat.com/erp-kit/postman/awalchat-erp-kit.postman_collection.json` (folder 05)
- VB.NET sample (`InvoiceSender`): `https://docs.awalchat.com/erp-kit/awalchat-erp-kit-vbnet.zip`
- Docs: `https://docs.awalchat.com/en/docs/api/invoices`
