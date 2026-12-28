<?php

declare(strict_types=1);

namespace AwalChat\ErpKit;

final class MappingException extends \RuntimeException
{
}

/**
 * The value of one mapped source for a document, formatted.
 * source: field (ready field) | custom (user field) | fixed (constant)
 * format: text | money (+currency) | number (+decimals) | date (+pattern, tokens yyyy MM dd) | template (+pattern with {value})
 */
final class ValueResolver
{
    /** @param array<string, mixed>|null $spec */
    public static function resolve(?array $spec, array $document): string
    {
        if ($spec === null) {
            throw new MappingException('A value has no mapping.');
        }
        $source = $spec['source'] ?? 'field';
        $key = $spec['key'] ?? null;
        $raw = match ($source) {
            'fixed' => (string) ($spec['value'] ?? ''),
            'custom' => $document['custom'][$key] ?? null,
            'field' => $document['fields'][$key] ?? null,
            default => throw new MappingException("Unknown source: {$source}"),
        };
        if ($raw === null || trim((string) $raw) === '') {
            throw new MappingException("No value for {$source} \"{$key}\" in document {$document['id']}.");
        }

        return self::format((string) $raw, $spec);
    }

    /** @param array<string, mixed> $spec */
    public static function format(string $raw, array $spec): string
    {
        $text = trim($raw);
        switch ($spec['format'] ?? 'text') {
            case 'text':
                return $text;
            case 'money':
                $out = number_format(round(self::number($text), 2), 2, '.', ',');
                return $out . (!empty($spec['currency']) ? ' ' . $spec['currency'] : '');
            case 'number':
                $decimals = (int) ($spec['decimals'] ?? 0);
                return number_format(round(self::number($text), $decimals), $decimals, '.', '');
            case 'date':
                $day = \DateTimeImmutable::createFromFormat('!Y-m-d', substr($text, 0, 10));
                if ($day === false) {
                    throw new MappingException("Not a date: {$text}");
                }
                return strtr($spec['pattern'] ?? 'yyyy-MM-dd', ['yyyy' => $day->format('Y'), 'MM' => $day->format('m'), 'dd' => $day->format('d')]);
            case 'template':
                return str_replace('{value}', $text, (string) ($spec['pattern'] ?? '{value}'));
        }
        throw new MappingException('Unknown format: ' . $spec['format']);
    }

    private static function number(string $text): float
    {
        $clean = str_replace(',', '', $text);
        if (!is_numeric($clean)) {
            throw new MappingException("Not a number: {$text}");
        }
        return (float) $clean;
    }
}

/** International digits for the API: no +, no 00, no spaces; 8 to 15 digits, else null. */
final class Phone
{
    public static function normalize(?string $raw): ?string
    {
        $digits = preg_replace('/\D/', '', (string) $raw);
        if (str_starts_with($digits, '00')) {
            $digits = substr($digits, 2);
        }
        $length = strlen($digits);

        return $length >= 8 && $length <= 15 ? $digits : null;
    }
}

/**
 * The setting of a send: this operation's setting for the branch, else its general setting (branch_id null),
 * else null (nothing is sent; log no_setting). Disabled settings are skipped.
 */
final class SettingResolver
{
    /** @param list<array<string, mixed>> $settings */
    public static function resolve(array $settings, string $operation, ?string $branchId, string $recipientType = 'customer'): ?array
    {
        $candidates = array_values(array_filter($settings, fn ($s) => ($s['is_enabled'] ?? true)
            && strcasecmp((string) $s['operation_code'], $operation) === 0
            && strcasecmp((string) ($s['recipient_type'] ?? 'customer'), $recipientType) === 0));
        if ($branchId !== null && $branchId !== '') {
            foreach ($candidates as $setting) {
                if (($setting['branch_id'] ?? null) === $branchId) {
                    return $setting;
                }
            }
        }
        foreach ($candidates as $setting) {
            if (empty($setting['branch_id'])) {
                return $setting;
            }
        }

        return null;
    }
}

/** HMAC-SHA256 signatures: the workspace signing key and AwalChat webhooks. */
final class Signatures
{
    /** X-Awal-Signature-256 = HMAC_SHA256("{domain}|{clientId}|{timestamp}", secret) */
    public static function request(string $domain, string $clientId, string $timestamp, string $secret): string
    {
        return hash_hmac('sha256', "{$domain}|{$clientId}|{$timestamp}", $secret);
    }

    /** X-Awal-Webhook-Signature = "v1=" + HMAC_SHA256(secret, timestamp + "." + rawBody); use the raw body as received. */
    public static function verifyWebhook(string $secret, string $timestamp, string $rawBody, string $header, int $maxAgeSeconds = 300): bool
    {
        if ($maxAgeSeconds > 0 && abs(time() - (int) $timestamp) > $maxAgeSeconds) {
            return false;
        }

        return hash_equals('v1=' . hash_hmac('sha256', $timestamp . '.' . $rawBody, $secret), trim($header));
    }
}
