// Read-only check (npm run live) against a real AwalChat (sends nothing). Values from the environment, never the command line:
// AWALCHAT_BASE_URL, and AWALCHAT_API_KEY or AWALCHAT_DOMAIN + AWALCHAT_CLIENT_ID + AWALCHAT_HMAC_SECRET.
import { AwalChatClient } from '../src/index.js'

const client = new AwalChatClient({
  baseUrl: process.env.AWALCHAT_BASE_URL || undefined,
  apiKey: process.env.AWALCHAT_API_KEY,
  domain: process.env.AWALCHAT_DOMAIN,
  clientId: process.env.AWALCHAT_CLIENT_ID,
  hmacSecret: process.env.AWALCHAT_HMAC_SECRET,
})

let failed = 0
const check = (name, ok) => {
  if (!ok) failed++
  console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}`)
}

check('live: WhatsApp numbers', (await client.whatsappNumbers()).length > 0)
const templates = await client.templates()
const sendable = templates.filter((t) => t.lines?.length)
check('live: templates with account and numbers', templates.length > 0)
console.log(`      ${templates.length} approved, ${sendable.length} sendable`)
if (sendable.length) {
  const first = sendable[0]
  console.log(`      ${first.name} — ${first.language} — ${first.account?.name}`)
  check('live: show', (await client.template(first.name, first.language)).name === first.name)
}
const foreign = await client.request('GET', 'v2/templates?phone_number_id=000000000')
check('live: foreign number refused', foreign.status === 422 && foreign.body?.code === 'unknown_phone_number_id')
process.exit(failed ? 1 : 0)
