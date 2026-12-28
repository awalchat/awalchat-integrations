# VB.NET sample — send WhatsApp templates from an ERP through AwalChat

A complete sample on **.NET Framework 4.8** (WinForms), no third-party library. Copy what you need into your system.

## Contents

| Folder | What |
|---|---|
| `src/AwalChat.ErpKit.Core` | Library: AwalChat client (API key or HMAC), templates, one request builder for every template type, setting resolution, custom fields, send log, invoices |
| `src/AwalChat.ErpKit.WinForms` | Screens: connection, send settings, setting editor, custom fields, send log, test send |
| `tests/AwalChat.ErpKit.Tests` | Offline tests: every template type is built and compared with the expected request in `../examples/template-types.json` |
| `sql/awalchat_erpkit.sql` | Kit tables in your SQL Server database |
| `build.cmd` | Builds everything and runs the tests with the .NET Framework compiler (no Visual Studio needed) |

## One setting per operation

Each operation has its own setting (template, sending number, variable mapping): sales invoice, receipt voucher, payment voucher, return, employee notice… A **branch** can have its own setting for the same operation. At send time: the operation's setting for this branch, else its general setting, else nothing is sent (`no_setting` in the log).

## Two phases

**A. Setup (once, "Send settings" screen):** pick operation + branch + recipient (customer / employee) → "Fetch templates" lists approved templates, each with **its WhatsApp account** and numbers (filter by account) → pick the template, then a sending number of **that account only** → one row per value the template needs, mapped to a **ready field**, a **custom field** or a **fixed value**, with a format (money, number, date, pattern) → preview with a real document → test send → save.

**B. Send (every document):** one line after saving a document:

```vb
Dim result = sender.Send("sales_invoice", invoiceNo, branchId)
Dim result2 = sender.Send("employee_notice", noticeId, Nothing, "employee")
```

## Build rules (in `TemplateRequestBuilder`)

- `POST /v2/w/message/template` with the `variables` object only.
- Numbered `{{1}}`: `[{"index":1,"value":...}]` sorted — order is what counts. Named: `[{"name":...,"value":...}]`, every name required.
- Link button: `value` is only the variable part of the link; in a named template it also carries the listed `name`.
- **Authentication (OTP): one code field** — AwalChat puts the same code in the copy button.
- A marketing coupon is its own value. A location header shows only in `GET /v2/templates/show`.
- Every request carries `uuid` = `operation-document-phone`: a retry never sends twice (`duplicate: true`).

## Run

1. Run `sql/awalchat_erpkit.sql`. 2. In `App.config`: the `Erp` connection string and one `document:<operation>` query per operation (column aliases = ready field keys). 3. Build with `AwalChat.ErpKit.sln` or `build.cmd`. 4. "Connection" screen: an `awk_…` API key (scopes `templates:read`, `messages:send`, `accounts:read`) or the HMAC signing key, from AwalChat > Settings > Integrations > API & webhooks (stored encrypted with DPAPI).

## Method 2: invoices
With the setting inside AwalChat (Settings > Integrations > ERP & invoices), keep each operation's `integration_uuid` in `AwalChatInvoiceRoutes` and call `InvoiceSender.Send(...)`. Fixed fields only; custom fields need method 1.

## Verify
`build.cmd` builds and runs the tests. Read-only live check (sends nothing): set `AWALCHAT_BASE_URL` and `AWALCHAT_API_KEY`, then `AwalChat.ErpKit.Tests.exe --live`.
