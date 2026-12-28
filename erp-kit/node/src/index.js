// AwalChat ERP kit — Node.js 18+ (built-in fetch and crypto, no dependency).
// Same rules as the VB.NET / PHP samples and the AI prompts; verified against ../examples/template-types.json.
import { createHmac, timingSafeEqual } from 'node:crypto'

export class MappingError extends Error {}

/** International digits for the API: no +, no 00, no spaces; 8 to 15 digits, else null. */
export function normalizePhone(raw) {
  let digits = String(raw ?? '').replace(/\D/g, '')
  if (digits.startsWith('00')) digits = digits.slice(2)
  return digits.length >= 8 && digits.length <= 15 ? digits : null
}

function round(value, decimals) {
  const factor = 10 ** decimals
  return Math.round((value + Number.EPSILON) * factor) / factor
}

function toNumber(text) {
  const value = Number(text.replace(/,/g, ''))
  if (!Number.isFinite(value)) throw new MappingError(`Not a number: ${text}`)
  return value
}

/** format: text | money (+currency) | number (+decimals) | date (+pattern yyyy MM dd) | template (+pattern with {value}) */
export function formatValue(raw, spec) {
  const text = String(raw).trim()
  switch (spec.format ?? 'text') {
    case 'text':
      return text
    case 'money': {
      const [whole, fraction] = round(toNumber(text), 2).toFixed(2).split('.')
      const grouped = whole.replace(/\B(?=(\d{3})+(?!\d))/g, ',')
      return `${grouped}.${fraction}` + (spec.currency ? ` ${spec.currency}` : '')
    }
    case 'number': {
      const decimals = Number(spec.decimals ?? 0)
      return round(toNumber(text), decimals).toFixed(decimals)
    }
    case 'date': {
      const match = /^(\d{4})-(\d{2})-(\d{2})/.exec(text)
      if (!match) throw new MappingError(`Not a date: ${text}`)
      return (spec.pattern ?? 'yyyy-MM-dd').replace('yyyy', match[1]).replace('MM', match[2]).replace('dd', match[3])
    }
    case 'template':
      return (spec.pattern ?? '{value}').replace('{value}', text)
    default:
      throw new MappingError(`Unknown format: ${spec.format}`)
  }
}

/** source: field (ready field of the operation) | custom (user field) | fixed (constant) */
export function resolveValue(spec, document) {
  if (!spec) throw new MappingError('A value has no mapping.')
  const source = spec.source ?? 'field'
  let raw
  if (source === 'fixed') raw = spec.value ?? ''
  else if (source === 'custom') raw = document.custom?.[spec.key]
  else if (source === 'field') raw = document.fields?.[spec.key]
  else throw new MappingError(`Unknown source: ${source}`)
  if (raw === undefined || raw === null || String(raw).trim() === '') {
    throw new MappingError(`No value for ${source} "${spec.key}" in document ${document.id}.`)
  }
  return formatValue(raw, spec)
}

/** The setting of a send: this operation's setting for the branch, else its general one, else null (no_setting). */
export function resolveSetting(settings, operation, branchId, recipientType = 'customer') {
  const candidates = settings.filter(
    (s) => (s.is_enabled ?? true) && s.operation_code === operation && (s.recipient_type ?? 'customer') === recipientType,
  )
  return (branchId && candidates.find((s) => s.branch_id === branchId)) || candidates.find((s) => !s.branch_id) || null
}

/** "{operation}-{document}-{phone}" (64 max): the same document to the same person sends once. */
export const idempotencyKey = (operation, documentId, phone) => `${operation}-${documentId}-${phone}`.slice(0, 64)

function buildHeader(spec, document) {
  const type = String(spec.type).toUpperCase()
  if (type === 'TEXT') return { type, value: resolveValue(spec, document) }
  if (['IMAGE', 'VIDEO', 'DOCUMENT'].includes(type)) {
    const header = { type }
    if (spec.media === 'file') header.source = 'file' // + multipart header_media
    else {
      header.source = 'url'
      header.value = resolveValue(spec, document)
    }
    if (spec.filename) header.filename = resolveValue(spec.filename, document)
    return header
  }
  if (type === 'LOCATION') {
    const loc = spec.location
    const location = {
      latitude: Number(resolveValue(loc.latitude, document)),
      longitude: Number(resolveValue(loc.longitude, document)),
    }
    for (const key of ['name', 'address']) if (loc[key]) location[key] = resolveValue(loc[key], document)
    return { type, location }
  }
  throw new MappingError(`Unknown header type: ${type}`)
}

/**
 * The body of POST /v2/w/message/template for one document, from the saved setting of its operation.
 * template = an item of GET /v2/templates (or /show); setting = {operation_code, phone_number_id, delivery_mode?,
 * recipient: {phone, name?}, mapping: {header, body, buttons}}; document = {id, fields, custom}.
 */
export function buildTemplateRequest(template, setting, document) {
  const mapping = setting.mapping ?? {}
  const variables = template.variables ?? {}
  const phone = normalizePhone(resolveValue(setting.recipient?.phone, document))
  if (!phone) throw new MappingError(`The recipient phone of document ${document.id} is not a valid international number.`)

  const request = { template_name: template.name, language: template.language, phone }
  if (setting.recipient?.name) request.name = resolveValue(setting.recipient.name, document)
  request.phone_number_id = setting.phone_number_id
  if (setting.delivery_mode) request.delivery_mode = setting.delivery_mode
  request.uuid = idempotencyKey(setting.operation_code, document.id, phone)

  const built = {}
  if (variables.header && !mapping.header) throw new MappingError(`${template.name}: the header needs a mapping.`)
  if (mapping.header) built.header = buildHeader(mapping.header, document)

  const named = String(template.parameter_format ?? 'POSITIONAL').toUpperCase() === 'NAMED'
  // Numbered variables bind by array ORDER: always send them sorted 1, 2, 3.
  const ordered = named ? variables.body ?? [] : [...(variables.body ?? [])].sort((a, b) => a.index - b.index)
  built.body = ordered.map((variable) => {
    const spec = (mapping.body ?? []).find((s) => (named ? s.name === variable.name : Number(s.index) === variable.index))
    if (!spec) throw new MappingError(`${template.name}: body variable ${named ? variable.name : variable.index} has no mapping.`)
    return named ? { name: variable.name, value: resolveValue(spec, document) } : { index: variable.index, value: resolveValue(spec, document) }
  })

  const authentication = String(template.category ?? '').toUpperCase() === 'AUTHENTICATION'
  const buttons = []
  for (const variable of variables.buttons ?? []) {
    const type = String(variable.type).toUpperCase()
    // AUTHENTICATION: AwalChat fills the copy-code button from the body code.
    if (authentication && (type === 'URL' || type === 'COPY_CODE')) continue
    const spec = (mapping.buttons ?? []).find((s) => String(s.type).toUpperCase() === type && Number(s.index) === variable.index)
    if (type === 'URL' || type === 'COPY_CODE') {
      if (!spec) throw new MappingError(`${template.name}: button ${variable.index} has no mapping.`)
      const button = { type, index: variable.index }
      if (variable.name) button.name = variable.name // NAMED templates: refused without the button's name
      button.value = resolveValue(spec, document)
      buttons.push(button)
    } else if (type === 'FLOW' && spec) {
      const button = { type, index: variable.index }
      if (spec.data?.length) button.data = spec.data.map((d) => ({ name: d.name, value: resolveValue(d, document) }))
      buttons.push(button)
    }
  }
  if (buttons.length) built.buttons = buttons

  request.variables = built
  return request
}

/** X-Awal-Signature-256 of the workspace HMAC key. */
export const requestSignature = (domain, clientId, timestamp, secret) =>
  createHmac('sha256', secret).update(`${domain}|${clientId}|${timestamp}`).digest('hex')

/** X-Awal-Webhook-Signature = "v1=" + HMAC_SHA256(secret, timestamp + "." + rawBody); use the raw body as received. */
export function verifyWebhook(secret, timestamp, rawBody, header, maxAgeSeconds = 300) {
  if (maxAgeSeconds > 0 && Math.abs(Date.now() / 1000 - Number(timestamp)) > maxAgeSeconds) return false
  const expected = Buffer.from('v1=' + createHmac('sha256', secret).update(`${timestamp}.${rawBody}`).digest('hex'))
  const given = Buffer.from(String(header).trim())
  return expected.length === given.length && timingSafeEqual(expected, given)
}

/**
 * AwalChat developer API client. Options: { apiKey } (recommended) or { domain, clientId, hmacSecret };
 * values from AwalChat > Settings > Integrations > API & webhooks — server side only.
 */
export class AwalChatClient {
  constructor({ baseUrl = 'https://api.awalchat.com/api/developer', apiKey, domain, clientId, hmacSecret, attempts = 3 } = {}) {
    Object.assign(this, { baseUrl: baseUrl.replace(/\/$/, ''), apiKey, domain, clientId, hmacSecret, attempts })
  }

  headers() {
    if (this.apiKey) return { 'X-Awal-Api-Key': this.apiKey }
    if (!this.domain || !this.clientId || !this.hmacSecret) throw new Error('Set apiKey, or domain + clientId + hmacSecret.')
    const timestamp = String(Math.floor(Date.now() / 1000))
    return {
      'X-Domain': this.domain,
      'X-Client-ID': this.clientId,
      'X-Timestamp': timestamp,
      'X-Awal-Signature-256': requestSignature(this.domain, this.clientId, timestamp, this.hmacSecret),
    }
  }

  /** Retries 429 / 409 / 5xx / network errors (1s, 2s, 4s). Returns { status, body }. */
  async request(method, path, { json, form } = {}) {
    for (let attempt = 1; ; attempt++) {
      let answer
      try {
        const init = { method, headers: { Accept: 'application/json', ...this.headers() } }
        if (json) {
          init.headers['Content-Type'] = 'application/json'
          init.body = JSON.stringify(json)
        } else if (form) init.body = form
        const response = await fetch(`${this.baseUrl}/${path.replace(/^\//, '')}`, init)
        answer = { status: response.status, body: await response.json().catch(() => null) }
      } catch (error) {
        answer = { status: 0, body: { status: false, message: error.message } }
      }
      const retry = answer.status === 0 || answer.status === 409 || answer.status === 429 || answer.status >= 500
      if (!retry || attempt >= this.attempts) return answer
      await new Promise((resolve) => setTimeout(resolve, 1000 * 2 ** (attempt - 1)))
    }
  }

  async ok(promise) {
    const answer = await promise
    if (answer.status < 200 || answer.status >= 300 || answer.body?.status !== true) {
      throw new Error(`AwalChat ${answer.status}: ${answer.body?.message ?? answer.body?.msg ?? 'error'}`)
    }
    return answer.body
  }

  /** GET /accounts?platform=whatsapp */
  async whatsappNumbers() {
    return (await this.ok(this.request('GET', 'accounts?platform=whatsapp'))).data
  }

  /** GET /v2/templates — approved templates with account.name and lines[]; phoneNumberId = that number's only. */
  async templates(phoneNumberId) {
    const query = 'v2/templates?status=APPROVED&limit=-1' + (phoneNumberId ? `&phone_number_id=${encodeURIComponent(phoneNumberId)}` : '')
    return (await this.ok(this.request('GET', query))).data
  }

  /** GET /v2/templates/show — also lists a LOCATION header (the list shows it as null). */
  async template(name, language) {
    return (await this.ok(this.request('GET', `v2/templates/show?name=${encodeURIComponent(name)}&language=${encodeURIComponent(language)}`))).data
  }

  /** POST /v2/w/message/template (the request's uuid makes a retry answer duplicate:true). */
  sendTemplate(request) {
    return this.request('POST', 'v2/w/message/template', { json: request })
  }

  /** POST /invoice-message (method 2): fields as strings; pdf = { blob, filename } optional. */
  sendInvoice(fields, pdf) {
    const form = new FormData()
    for (const [key, value] of Object.entries(fields)) form.append(key, String(value))
    if (pdf) form.append('header_media', pdf.blob, pdf.filename)
    return this.request('POST', 'invoice-message', { form })
  }

  /** GET /invoice-message/{correlation_id} */
  invoiceStatus(correlationId) {
    return this.request('GET', `invoice-message/${encodeURIComponent(correlationId)}`)
  }
}
