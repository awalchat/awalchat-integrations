<?php

declare(strict_types=1);

/*
 * Method 1 end to end for one document (run after saving an invoice in your ERP).
 * Settings and documents come from YOUR database; arrays stand in for them here.
 *
 *   AWALCHAT_API_KEY=awk_... php examples/send-sales-invoice.php
 */

require __DIR__ . '/../src/Support.php';
require __DIR__ . '/../src/TemplateRequestBuilder.php';
require __DIR__ . '/../src/Client.php';

use AwalChat\ErpKit\Client;
use AwalChat\ErpKit\SettingResolver;
use AwalChat\ErpKit\TemplateRequestBuilder;

$client = new Client(['api_key' => getenv('AWALCHAT_API_KEY')]);

// Phase A (setting screen, once): the admin picked a template (shown with its WhatsApp account), a number of that
// account, and mapped each variable. One saved setting per operation (+ branch + recipient type).
$settings = [[
    'operation_code' => 'sales_invoice', 'branch_id' => null, 'recipient_type' => 'customer', 'is_enabled' => true,
    'template_name' => 'sales_invoice_pdf', 'language' => 'ar', 'phone_number_id' => 'YOUR_PHONE_NUMBER_ID',
    'recipient' => ['phone' => ['source' => 'field', 'key' => 'customer_phone'], 'name' => ['source' => 'field', 'key' => 'customer_name']],
    'mapping' => [
        'header' => ['type' => 'DOCUMENT', 'media' => 'url', 'source' => 'field', 'key' => 'invoice_pdf_url',
                     'filename' => ['source' => 'field', 'key' => 'invoice_number', 'format' => 'template', 'pattern' => 'Invoice-{value}.pdf']],
        'body' => [
            ['index' => 1, 'source' => 'field', 'key' => 'customer_name'],
            ['index' => 2, 'source' => 'field', 'key' => 'invoice_number'],
            ['index' => 3, 'source' => 'field', 'key' => 'invoice_total', 'format' => 'money', 'currency' => 'SAR'],
        ],
        'buttons' => [],
    ],
]];

// Phase B (every document): pick the setting, read the document, build, send.
$setting = SettingResolver::resolve($settings, 'sales_invoice', 'BR-RIYADH');
if ($setting === null) {
    exit("no_setting\n"); // log it; nothing is sent
}
$document = [
    'id' => 'INV-1001',
    'fields' => ['customer_phone' => 'YOUR_TEST_NUMBER', 'customer_name' => 'سارة', 'invoice_number' => 'INV-1001',
                 'invoice_total' => '2300', 'invoice_pdf_url' => 'https://erp.example.com/files/INV-1001.pdf'],
    'custom' => [],
];
$template = $client->template($setting['template_name'], $setting['language']);
$request = TemplateRequestBuilder::build($template, $setting, $document);
$answer = $client->sendTemplate($request);

echo $answer['status'] . ' ' . json_encode($answer['body'], JSON_UNESCAPED_UNICODE) . "\n";
// 200 + message.messageId = sent · 200 + duplicate:true = already sent with this uuid · 422 = fix the setting
