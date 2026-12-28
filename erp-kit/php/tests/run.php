<?php

declare(strict_types=1);

/**
 * Offline tests (no network): php tests/run.php [path to template-types.json]
 * Every template type is built from its saved setting and document and compared with its expected_request.
 * Live read-only check (sends nothing): php tests/run.php --live   (AWALCHAT_BASE_URL + AWALCHAT_API_KEY, or
 * AWALCHAT_DOMAIN + AWALCHAT_CLIENT_ID + AWALCHAT_HMAC_SECRET in the environment).
 */

require __DIR__ . '/../src/Support.php';
require __DIR__ . '/../src/TemplateRequestBuilder.php';
require __DIR__ . '/../src/Client.php';

use AwalChat\ErpKit\Client;
use AwalChat\ErpKit\MappingException;
use AwalChat\ErpKit\Phone;
use AwalChat\ErpKit\SettingResolver;
use AwalChat\ErpKit\Signatures;
use AwalChat\ErpKit\TemplateRequestBuilder;
use AwalChat\ErpKit\ValueResolver;

$passed = 0;
$failed = 0;
$check = function (string $name, bool $ok, string $detail = '') use (&$passed, &$failed): void {
    $ok ? $passed++ : $failed++;
    echo ($ok ? 'PASS  ' : 'FAIL  ') . $name . ($ok || $detail === '' ? '' : "\n      " . $detail) . "\n";
};
$canonical = function ($value) use (&$canonical) {
    if (is_array($value)) {
        if (!array_is_list($value)) {
            ksort($value);
        }
        return array_map($canonical, $value);
    }
    return is_int($value) ? (float) $value : $value;
};

if (($argv[1] ?? '') === '--live') {
    $client = new Client(array_filter([
        'base_url' => getenv('AWALCHAT_BASE_URL') ?: null,
        'api_key' => getenv('AWALCHAT_API_KEY') ?: null,
        'domain' => getenv('AWALCHAT_DOMAIN') ?: null,
        'client_id' => getenv('AWALCHAT_CLIENT_ID') ?: null,
        'hmac_secret' => getenv('AWALCHAT_HMAC_SECRET') ?: null,
    ]));
    $check('live: WhatsApp numbers', count($client->whatsappNumbers()) > 0);
    $templates = $client->templates();
    $sendable = array_values(array_filter($templates, fn ($t) => !empty($t['lines'])));
    $check('live: templates with account and numbers', count($templates) > 0);
    echo '      ' . count($templates) . ' approved, ' . count($sendable) . " sendable\n";
    if ($sendable) {
        $first = $sendable[0];
        echo "      {$first['name']} — {$first['language']} — {$first['account']['name']}\n";
        $check('live: show', $client->template($first['name'], $first['language'])['name'] === $first['name']);
    }
    $foreign = $client->request('GET', 'v2/templates?phone_number_id=000000000');
    $check('live: foreign number refused', $foreign['status'] === 422 && ($foreign['body']['code'] ?? '') === 'unknown_phone_number_id');
    echo "{$passed} passed, {$failed} failed\n";
    exit($failed === 0 ? 0 : 1);
}

$path = $argv[1] ?? __DIR__ . '/../../examples/template-types.json';
$examples = json_decode((string) file_get_contents($path), true)['types'];

foreach ($examples as $example) {
    try {
        $built = TemplateRequestBuilder::build($example['listed'], $example['setting'], $example['document']);
        $expected = json_encode($canonical($example['expected_request']), JSON_UNESCAPED_UNICODE);
        $actual = json_encode($canonical($built), JSON_UNESCAPED_UNICODE);
        $check("{$example['id']}: request", $expected === $actual, "expected {$expected}\n      actual   {$actual}");
    } catch (Throwable $e) {
        $check("{$example['id']}: request", false, get_class($e) . ': ' . $e->getMessage());
    }
}

// Authentication: the code once, no button even if a server lists one.
$auth = [
    'name' => 'login_otp', 'language' => 'ar', 'category' => 'AUTHENTICATION', 'parameter_format' => 'POSITIONAL',
    'variables' => ['header' => null, 'body' => [['index' => 1]], 'buttons' => [['type' => 'URL', 'index' => 0]]],
];
$built = TemplateRequestBuilder::build($auth, [
    'operation_code' => 'login_otp', 'phone_number_id' => 'PNID',
    'recipient' => ['phone' => ['source' => 'field', 'key' => 'p']],
    'mapping' => ['header' => null, 'body' => [['index' => 1, 'source' => 'field', 'key' => 'otp']], 'buttons' => []],
], ['id' => 'S1', 'fields' => ['p' => '+966 50 000 0001', 'otp' => '482913'], 'custom' => []]);
$check('authentication: code once, no button', $built['variables'] === ['body' => [['index' => 1, 'value' => '482913']]]);

$settings = [
    ['id' => 1, 'operation_code' => 'sales_invoice', 'branch_id' => null, 'recipient_type' => 'customer'],
    ['id' => 2, 'operation_code' => 'sales_invoice', 'branch_id' => 'BR-JEDDAH', 'recipient_type' => 'customer'],
    ['id' => 3, 'operation_code' => 'sales_invoice', 'branch_id' => 'BR-RIYADH', 'recipient_type' => 'customer', 'is_enabled' => false],
    ['id' => 4, 'operation_code' => 'sales_invoice', 'branch_id' => null, 'recipient_type' => 'employee'],
];
$check('setting: branch first', SettingResolver::resolve($settings, 'sales_invoice', 'BR-JEDDAH')['id'] === 2);
$check('setting: else general', SettingResolver::resolve($settings, 'sales_invoice', 'BR-DAMMAM')['id'] === 1);
$check('setting: disabled branch falls back', SettingResolver::resolve($settings, 'sales_invoice', 'BR-RIYADH')['id'] === 1);
$check('setting: per recipient', SettingResolver::resolve($settings, 'sales_invoice', null, 'employee')['id'] === 4);
$check('setting: none', SettingResolver::resolve($settings, 'payment_voucher', null) === null);

$check('phone: normalized', Phone::normalize('+966 50 000 0001') === '966500000001' && Phone::normalize('00966500000001') === '966500000001');
$check('phone: too short', Phone::normalize('12345') === null);
$check('format: money', ValueResolver::format('12450.5', ['format' => 'money', 'currency' => 'SAR']) === '12,450.50 SAR');
$check('format: date', ValueResolver::format('2026-12-28T10:00:00', ['format' => 'date', 'pattern' => 'dd/MM/yyyy']) === '28/12/2026');
$refused = false;
try {
    ValueResolver::resolve(['source' => 'field', 'key' => 'missing'], ['id' => 'D1', 'fields' => [], 'custom' => []]);
} catch (MappingException) {
    $refused = true;
}
$check('mapping: missing value refused', $refused);
$check('hmac: request signature', Signatures::request('erp.example.com', '8b1f2c3d-0000-4000-8000-00000000abcd', '1767225600', 'test-secret')
    === '895dd1bb34b58cca6e867e2afca3b5b101006c37c241dacea82bac2a6ba30662');
$check('webhook: signature', Signatures::verifyWebhook('whsec-test', '1767225600', '{"event":"message.status_changed"}',
    'v1=139e2680593dd9ca78de27697bf754909a819a775e15893688abb890571a885b', 0));

echo "\n{$passed} passed, {$failed} failed\n";
exit($failed === 0 ? 0 : 1);
