<?php

declare(strict_types=1);

namespace AwalChat\ErpKit;

/**
 * Builds the body of POST /v2/w/message/template for one document from the saved setting of its operation.
 * Same rules as the VB.NET sample and the AI prompts; verified against ../examples/template-types.json.
 *
 * A setting (one per operation + branch + recipient type):
 *   ['operation_code' => 'sales_invoice', 'phone_number_id' => '…', 'delivery_mode' => null|'direct_send',
 *    'recipient' => ['phone' => spec, 'name' => spec|null],
 *    'mapping'   => ['header' => spec|null, 'body' => [spec…], 'buttons' => [spec…]]]
 * A source spec: ['source' => 'field'|'custom'|'fixed', 'key' => …|'value' => …, 'format' => …]
 * A document: ['id' => 'INV-1001', 'fields' => [...ready fields], 'custom' => [...custom fields]]
 */
final class TemplateRequestBuilder
{
    /**
     * @param array<string, mixed> $template a template as GET /v2/templates (or /show) returns it
     * @param array<string, mixed> $setting
     * @param array<string, mixed> $document
     * @return array<string, mixed>
     */
    public static function build(array $template, array $setting, array $document): array
    {
        $mapping = $setting['mapping'] ?? [];
        $variables = $template['variables'] ?? [];
        $phone = Phone::normalize(ValueResolver::resolve($setting['recipient']['phone'] ?? null, $document));
        if ($phone === null) {
            throw new MappingException("The recipient phone of document {$document['id']} is not a valid international number.");
        }

        $request = [
            'template_name' => $template['name'],
            'language' => $template['language'],
            'phone' => $phone,
        ];
        if (!empty($setting['recipient']['name'])) {
            $request['name'] = ValueResolver::resolve($setting['recipient']['name'], $document);
        }
        $request['phone_number_id'] = $setting['phone_number_id'];
        if (!empty($setting['delivery_mode'])) {
            $request['delivery_mode'] = $setting['delivery_mode'];
        }
        $request['uuid'] = self::idempotencyKey((string) $setting['operation_code'], (string) $document['id'], $phone);

        $built = [];
        $header = $mapping['header'] ?? null;
        if (!empty($variables['header']) && empty($header)) {
            throw new MappingException("{$template['name']}: the header needs a mapping.");
        }
        if (!empty($header)) {
            $built['header'] = self::header($header, $document);
        }
        $built['body'] = self::body($template, $mapping['body'] ?? [], $document);
        $buttons = self::buttons($template, $mapping['buttons'] ?? [], $document);
        if ($buttons !== []) {
            $built['buttons'] = $buttons;
        }

        $request['variables'] = $built;

        return $request;
    }

    /** "{operation}-{document}-{phone}" (64 max): the same document to the same person sends once. */
    public static function idempotencyKey(string $operation, string $documentId, string $phone): string
    {
        return substr("{$operation}-{$documentId}-{$phone}", 0, 64);
    }

    /** @param array<string, mixed> $spec */
    private static function header(array $spec, array $document): array
    {
        $type = strtoupper((string) $spec['type']);
        switch ($type) {
            case 'TEXT':
                return ['type' => 'TEXT', 'value' => ValueResolver::resolve($spec, $document)];
            case 'IMAGE':
            case 'VIDEO':
            case 'DOCUMENT':
                $header = ['type' => $type];
                if (($spec['media'] ?? 'url') === 'file') {
                    $header['source'] = 'file'; // + multipart header_media
                } else {
                    $header['source'] = 'url';
                    $header['value'] = ValueResolver::resolve($spec, $document);
                }
                if (!empty($spec['filename'])) {
                    $header['filename'] = ValueResolver::resolve($spec['filename'], $document);
                }
                return $header;
            case 'LOCATION':
                $loc = $spec['location'];
                $location = [
                    'latitude' => (float) ValueResolver::resolve($loc['latitude'], $document),
                    'longitude' => (float) ValueResolver::resolve($loc['longitude'], $document),
                ];
                foreach (['name', 'address'] as $key) {
                    if (!empty($loc[$key])) {
                        $location[$key] = ValueResolver::resolve($loc[$key], $document);
                    }
                }
                return ['type' => 'LOCATION', 'location' => $location];
        }
        throw new MappingException("Unknown header type: {$type}");
    }

    private static function body(array $template, array $specs, array $document): array
    {
        $named = strtoupper((string) ($template['parameter_format'] ?? 'POSITIONAL')) === 'NAMED';
        $variables = $template['variables']['body'] ?? [];
        if (!$named) {
            // Numbered variables bind by array ORDER: always send them sorted 1, 2, 3.
            usort($variables, fn ($a, $b) => ($a['index'] ?? 0) <=> ($b['index'] ?? 0));
        }

        $body = [];
        foreach ($variables as $variable) {
            $key = $named ? $variable['name'] : (int) $variable['index'];
            $spec = null;
            foreach ($specs as $candidate) {
                if (($named && ($candidate['name'] ?? null) === $key) || (!$named && (int) ($candidate['index'] ?? -1) === $key)) {
                    $spec = $candidate;
                }
            }
            if ($spec === null) {
                throw new MappingException("{$template['name']}: body variable {$key} has no mapping.");
            }
            $body[] = [$named ? 'name' : 'index' => $key, 'value' => ValueResolver::resolve($spec, $document)];
        }

        return $body;
    }

    private static function buttons(array $template, array $specs, array $document): array
    {
        $authentication = strtoupper((string) ($template['category'] ?? '')) === 'AUTHENTICATION';
        $buttons = [];
        foreach ($template['variables']['buttons'] ?? [] as $variable) {
            $type = strtoupper((string) $variable['type']);
            // AUTHENTICATION: AwalChat fills the copy-code button from the body code.
            if ($authentication && in_array($type, ['URL', 'COPY_CODE'], true)) {
                continue;
            }
            $spec = null;
            foreach ($specs as $candidate) {
                if (strtoupper((string) ($candidate['type'] ?? '')) === $type && (int) ($candidate['index'] ?? -1) === (int) $variable['index']) {
                    $spec = $candidate;
                }
            }
            if ($type === 'URL' || $type === 'COPY_CODE') {
                if ($spec === null) {
                    throw new MappingException("{$template['name']}: button {$variable['index']} has no mapping.");
                }
                $button = ['type' => $type, 'index' => (int) $variable['index']];
                if (!empty($variable['name'])) {
                    $button['name'] = $variable['name']; // NAMED templates: refused without the button's name
                }
                $button['value'] = ValueResolver::resolve($spec, $document);
                $buttons[] = $button;
            } elseif ($type === 'FLOW' && $spec !== null) {
                $button = ['type' => 'FLOW', 'index' => (int) $variable['index']];
                if (!empty($spec['data'])) {
                    $button['data'] = array_map(
                        fn ($d) => ['name' => $d['name'], 'value' => ValueResolver::resolve($d, $document)],
                        $spec['data']
                    );
                }
                $buttons[] = $button;
            }
        }

        return $buttons;
    }
}
