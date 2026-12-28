// Offline tests: npm test (no network). Live read-only check: npm run live (scripts/live.js)
import { test } from 'node:test'
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import {
  buildTemplateRequest, formatValue, normalizePhone, requestSignature, resolveSetting, resolveValue, verifyWebhook, MappingError,
} from '../src/index.js'

const examples = JSON.parse(readFileSync(fileURLToPath(new URL('../../examples/template-types.json', import.meta.url)), 'utf8')).types

for (const example of examples) {
  test(`${example.id}: request`, () => {
    assert.deepEqual(buildTemplateRequest(example.listed, example.setting, example.document), example.expected_request)
  })
}

test('authentication: code once, no button', () => {
  const template = {
    name: 'login_otp', language: 'ar', category: 'AUTHENTICATION', parameter_format: 'POSITIONAL',
    variables: { header: null, body: [{ index: 1 }], buttons: [{ type: 'URL', index: 0 }] },
  }
  const setting = {
    operation_code: 'login_otp', phone_number_id: 'PNID', recipient: { phone: { source: 'field', key: 'p' } },
    mapping: { header: null, body: [{ index: 1, source: 'field', key: 'otp' }], buttons: [] },
  }
  const request = buildTemplateRequest(template, setting, { id: 'S1', fields: { p: '+966 50 000 0001', otp: '482913' }, custom: {} })
  assert.deepEqual(request.variables, { body: [{ index: 1, value: '482913' }] })
})

test('setting: branch → general → none', () => {
  const settings = [
    { id: 1, operation_code: 'sales_invoice', branch_id: null },
    { id: 2, operation_code: 'sales_invoice', branch_id: 'BR-JEDDAH' },
    { id: 3, operation_code: 'sales_invoice', branch_id: 'BR-RIYADH', is_enabled: false },
    { id: 4, operation_code: 'sales_invoice', branch_id: null, recipient_type: 'employee' },
  ]
  assert.equal(resolveSetting(settings, 'sales_invoice', 'BR-JEDDAH').id, 2)
  assert.equal(resolveSetting(settings, 'sales_invoice', 'BR-DAMMAM').id, 1)
  assert.equal(resolveSetting(settings, 'sales_invoice', 'BR-RIYADH').id, 1)
  assert.equal(resolveSetting(settings, 'sales_invoice', null, 'employee').id, 4)
  assert.equal(resolveSetting(settings, 'payment_voucher', null), null)
})

test('phone and formats', () => {
  assert.equal(normalizePhone('+966 50 000 0001'), '966500000001')
  assert.equal(normalizePhone('00966500000001'), '966500000001')
  assert.equal(normalizePhone('12345'), null)
  assert.equal(formatValue('12450.5', { format: 'money', currency: 'SAR' }), '12,450.50 SAR')
  assert.equal(formatValue('3.456', { format: 'number', decimals: 2 }), '3.46')
  assert.equal(formatValue('2026-12-28T10:00:00', { format: 'date', pattern: 'dd/MM/yyyy' }), '28/12/2026')
  assert.throws(() => resolveValue({ source: 'field', key: 'missing' }, { id: 'D1', fields: {}, custom: {} }), MappingError)
})

test('signatures', () => {
  assert.equal(
    requestSignature('erp.example.com', '8b1f2c3d-0000-4000-8000-00000000abcd', '1767225600', 'test-secret'),
    '895dd1bb34b58cca6e867e2afca3b5b101006c37c241dacea82bac2a6ba30662',
  )
  const header = 'v1=139e2680593dd9ca78de27697bf754909a819a775e15893688abb890571a885b'
  assert.ok(verifyWebhook('whsec-test', '1767225600', '{"event":"message.status_changed"}', header, 0))
  assert.ok(!verifyWebhook('whsec-test', '1767225600', '{"event":"message.status_changed"} ', header, 0))
})
