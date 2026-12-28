# Python — AwalChat ERP kit

Python 3.10+, standard library only (fits Odoo modules and scripts).

| | |
|---|---|
| `awalchat_erp/__init__.py` | `AwalChatClient` (API key or HMAC, retries with the same `uuid`), `build_template_request` (every template type → `variables` object), `resolve_setting` (branch → general → none), `resolve_value` / `format_value`, `verify_webhook` |
| `tests/test_builder.py` | Builds the 15 template types of `../examples/template-types.json` and compares with `expected_request` |
| `tests/live.py` | Read-only check against AwalChat (sends nothing) |

```bash
python -m unittest discover -s tests     # offline tests
python tests/live.py                     # AWALCHAT_API_KEY (or the HMAC values) in the environment
```

```python
from awalchat_erp import AwalChatClient, build_template_request, resolve_setting

client = AwalChatClient(api_key=os.environ["AWALCHAT_API_KEY"])
setting = resolve_setting(saved_settings, "sales_invoice", branch_id)   # one setting per operation (+ branch)
if setting is None:
    log_skipped("no_setting")
else:
    template = client.template(setting["template_name"], setting["language"])
    status, body = client.send_template(build_template_request(template, setting, document))
```

## بالعربية
نموذج Python بالمكتبة القياسية فقط (مناسب لوحدات Odoo): عميل الواجهة، وبانٍ واحد لكل أنواع القوالب، واختيار الإعداد لكل عملية وفرع، والتحقق من الويب هوك.
