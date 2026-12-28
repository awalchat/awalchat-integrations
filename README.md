# AwalChat integrations

Official examples for integrating with **[AwalChat](https://awalchat.com)** — the unified WhatsApp Business inbox. Start here to send WhatsApp templates from an ERP, an accounting system or your own backend.

> **العربية:** [README.ar.md](README.ar.md)

## ERP template kit — `erp-kit/`

Send WhatsApp templates when something happens in your system: a sales invoice, a receipt voucher, a payment voucher, a return, an employee notice…

| | Method 1 — direct template send | Method 2 — invoices |
|---|---|---|
| Where the template is picked and mapped | **In your system**: a setting screen fetches AwalChat templates (each shown with its WhatsApp account), the user maps every variable | **In AwalChat**: Settings › Integrations › ERP & invoices |
| What you send | `POST /v2/w/message/template` with the `variables` object | `POST /invoice-message` with the document fields |
| Custom fields | Yes | No (fixed fields) |
| Duplicates | `uuid` in the request | Built in (document number) |

**Core principle: one setting per operation** (and optionally per branch and recipient type). The sales invoice uses its own template, the receipt voucher its own, employee notices their own. At send time: the branch's setting → else the operation's general setting → else nothing is sent.

| Folder | What | Verified by |
|---|---|---|
| [`erp-kit/examples/template-types.json`](erp-kit/examples/template-types.json) | One complete example per template type (15): the template as listed, the setting screen fields, the saved setting, a document and the **expected request** | — (the reference every language tests against) |
| [`erp-kit/postman/`](erp-kit/postman) | Postman collection + environment: both methods, one request per template type, errors, duplicates | — |
| [`erp-kit/prompts/`](erp-kit/prompts) | Instructions to give an AI coding assistant so it builds the integration in your stack (Arabic + English) | — |
| [`erp-kit/vbnet/`](erp-kit/vbnet) | Complete .NET Framework 4.8 sample: WinForms setting screens, custom fields, send log, SQL Server tables | `build.cmd` |
| [`erp-kit/php/`](erp-kit/php) | PHP 8.1+, no Composer package | `php tests/run.php` |
| [`erp-kit/node/`](erp-kit/node) | Node.js 18+, no dependency | `npm test` |
| [`erp-kit/python/`](erp-kit/python) | Python 3.10+, standard library (fits Odoo) | `python -m unittest` |

Every language builds the 15 template types and must produce exactly the `expected_request` of `template-types.json` — CI runs it on every change.

## Authentication

Both are accepted; get the values in AwalChat › Settings › Data & developers › API keys (New key › Connect my system through the API) and keep them on your server:

- **API key** (recommended): `X-Awal-Api-Key: awk_…` with scopes `templates:read`, `messages:send`, `accounts:read` (method 1) or `invoices:send` (method 2).
- **Workspace HMAC key**: `X-Client-ID`, `X-Domain`, `X-Timestamp`, `X-Awal-Signature-256` = hex(`HMAC_SHA256("{domain}|{clientId}|{timestamp}", secret)`).

## Key rules (all samples follow them)

- Send the `variables` object; it is required even when empty (`{"body": []}`).
- Numbered variables `{{1}}` bind by array **order** — send them sorted. Named variables bind by `name`; every name is required.
- Link button `value` = only the variable part of the link; in a named template it also carries the listed `name`.
- **Authentication (OTP) templates: one value** — AwalChat puts the same code in the copy button.
- `uuid` = `{operation}-{document}-{phone}`: retrying with the same uuid never sends twice (`duplicate: true`).

## Documentation

- ERP kit: https://docs.awalchat.com/en/docs/api/erp-kit
- Developer API: https://docs.awalchat.com/en/docs/api/overview

## License

[MIT](LICENSE). Security issues: see [SECURITY.md](SECURITY.md).
