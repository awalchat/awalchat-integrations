# Node.js — AwalChat ERP kit

Node.js 18+ (built-in `fetch` and `crypto`), no dependency.

| | |
|---|---|
| `src/index.js` | `AwalChatClient` (API key or HMAC, retries with the same `uuid`), `buildTemplateRequest` (every template type → `variables` object), `resolveSetting` (branch → general → none), `resolveValue` / `formatValue`, `verifyWebhook` |
| `test/builder.test.js` | Builds the 15 template types of `../examples/template-types.json` and compares with `expected_request` |
| `scripts/live.js` | Read-only check against AwalChat (sends nothing) |

```bash
npm test          # offline tests
npm run live      # AWALCHAT_API_KEY (or the HMAC values) in the environment
```

```js
import { AwalChatClient, buildTemplateRequest, resolveSetting } from './src/index.js'

const client = new AwalChatClient({ apiKey: process.env.AWALCHAT_API_KEY })
const setting = resolveSetting(savedSettings, 'sales_invoice', branchId)   // one setting per operation (+ branch)
if (!setting) return logSkipped('no_setting')
const template = await client.template(setting.template_name, setting.language)
const answer = await client.sendTemplate(buildTemplateRequest(template, setting, document))
// 200 message.messageId = sent · 200 duplicate:true = already sent with this uuid · 422 = fix the setting
```

## بالعربية
نموذج Node.js بلا مكتبات: عميل الواجهة، وبانٍ واحد لكل أنواع القوالب، واختيار الإعداد لكل عملية وفرع، والتحقق من الويب هوك. الاختبارات تبني الأنواع الـ 15 وتقارنها بالطلب المتوقع.
