# PHP — AwalChat ERP kit

PHP 8.1+ with `ext-curl`, no Composer package needed.

| File | What |
|---|---|
| `src/Client.php` | API client: API key (`X-Awal-Api-Key: awk_…`) or workspace HMAC key; retries 429/409/5xx with the same `uuid` |
| `src/TemplateRequestBuilder.php` | One builder for every template type: setting + document → `POST /v2/w/message/template` body (`variables` object) |
| `src/Support.php` | `ValueResolver` (field / custom / fixed + formats), `SettingResolver` (branch → general → none), `Phone`, `Signatures` (HMAC + webhooks) |
| `examples/send-sales-invoice.php` | Method 1 end to end for one invoice |
| `tests/run.php` | Builds the 15 template types of `../examples/template-types.json` and compares with `expected_request` |

```bash
php tests/run.php            # offline tests
php tests/run.php --live     # read-only check (AWALCHAT_API_KEY or the HMAC values in the environment)
```

## بالعربية
نموذج PHP بلا مكتبات: عميل الواجهة (مفتاح API أو HMAC)، وبانٍ واحد لكل أنواع القوالب، واختيار الإعداد لكل عملية وفرع، والتحقق من توقيع الويب هوك. الاختبارات تبني الأنواع الـ 15 وتقارنها بالطلب المتوقع. التفاصيل في `../prompts/METHOD1_DIRECT_TEMPLATE.ar.md`.
