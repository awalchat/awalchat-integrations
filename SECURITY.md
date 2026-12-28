# Security

## Reporting a vulnerability

Please **do not open a public issue** for a security problem in AwalChat or in these examples.
Email **developer@awalchat.com** with the details and steps to reproduce. We answer within 3 business days.

## Keys

- Never commit an API key (`awk_…`), an HMAC signing secret, an integration secret (`esk_…`) or a webhook secret.
  These examples read them from environment variables or encrypted storage only.
- A key that was exposed must be revoked at once in AwalChat › Settings › Data & developers › API keys.
- Keys belong on your server. Never call the AwalChat developer API from a browser or a mobile app.

---

## الأمان

لا تفتح Issue عامًا لثغرة أمنية. راسل **developer@awalchat.com** بالتفاصيل وخطوات إعادة المشكلة.
ولا ترفع أي مفتاح أو سرّ إلى المستودع أبدًا. والمفتاح الذي انكشف يُلغى فورًا من أول شات: الإعدادات ← البيانات والمطورين ← مفاتيح الربط.
