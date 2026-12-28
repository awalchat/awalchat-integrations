<?php

declare(strict_types=1);

namespace AwalChat\ErpKit;

/**
 * AwalChat developer API client (PHP 8.1+, ext-curl, no other dependency).
 *
 *   $client = new Client(['api_key' => getenv('AWALCHAT_API_KEY')]);                       // recommended
 *   $client = new Client(['domain' => …, 'client_id' => …, 'hmac_secret' => …]);            // workspace HMAC key
 *
 * Keys come from AwalChat > Settings > Integrations > API & webhooks. Keep them on the server, never in code.
 */
final class Client
{
    private string $baseUrl;

    /** @param array{base_url?: string, api_key?: string, domain?: string, client_id?: string, hmac_secret?: string, timeout?: int, attempts?: int} $options */
    public function __construct(private array $options)
    {
        $this->baseUrl = rtrim($options['base_url'] ?? 'https://api.awalchat.com/api/developer', '/');
    }

    /** GET /accounts?platform=whatsapp — the workspace's WhatsApp numbers (phone_number_id, phone, name, is_default). */
    public function whatsappNumbers(): array
    {
        return $this->ok($this->request('GET', 'accounts?platform=whatsapp'))['data'];
    }

    /** GET /v2/templates — approved templates, each with account.name and lines[]; $phoneNumberId = that number's only. */
    public function templates(?string $phoneNumberId = null): array
    {
        $query = 'v2/templates?status=APPROVED&limit=-1' . ($phoneNumberId ? '&phone_number_id=' . rawurlencode($phoneNumberId) : '');

        return $this->ok($this->request('GET', $query))['data'];
    }

    /** GET /v2/templates/show — one template (also lists a LOCATION header, which the list shows as null). */
    public function template(string $name, string $language): array
    {
        return $this->ok($this->request('GET', 'v2/templates/show?name=' . rawurlencode($name) . '&language=' . rawurlencode($language)))['data'];
    }

    /**
     * POST /v2/w/message/template. The request carries "uuid": a retry answers duplicate:true instead of sending twice.
     * $mediaFile: upload the media header (multipart header_media) when the setting sends it as a file.
     *
     * @return array{status: int, body: array|null}
     */
    public function sendTemplate(array $request, ?string $mediaFile = null): array
    {
        if ($mediaFile === null) {
            return $this->request('POST', 'v2/w/message/template', json: $request);
        }
        $form = array_map(fn ($v) => is_array($v) ? json_encode($v, JSON_UNESCAPED_UNICODE) : (string) $v, $request);
        $form['header_media'] = new \CURLFile($mediaFile);

        return $this->request('POST', 'v2/w/message/template', form: $form);
    }

    /** POST /invoice-message (method 2): fixed fields + optional PDF. */
    public function sendInvoice(array $fields, ?string $pdf = null): array
    {
        if ($pdf !== null) {
            $fields['header_media'] = new \CURLFile($pdf, 'application/pdf');
        }

        return $this->request('POST', 'invoice-message', form: $fields);
    }

    /** GET /invoice-message/{correlation_id} */
    public function invoiceStatus(string $correlationId): array
    {
        return $this->request('GET', 'invoice-message/' . rawurlencode($correlationId));
    }

    /**
     * Retries 429 / 409 / 5xx / network errors (1s, 2s, 4s); other answers return at once.
     *
     * @return array{status: int, body: array|null}
     */
    public function request(string $method, string $path, ?array $json = null, ?array $form = null): array
    {
        $attempts = max(1, (int) ($this->options['attempts'] ?? 3));
        for ($attempt = 1; ; $attempt++) {
            $answer = $this->once($method, $path, $json, $form);
            $retry = $answer['status'] === 0 || $answer['status'] === 409 || $answer['status'] === 429 || $answer['status'] >= 500;
            if (!$retry || $attempt >= $attempts) {
                return $answer;
            }
            sleep(2 ** ($attempt - 1));
        }
    }

    private function once(string $method, string $path, ?array $json, ?array $form): array
    {
        $headers = array_merge(['Accept: application/json'], $this->authHeaders());
        $curl = curl_init($this->baseUrl . '/' . ltrim($path, '/'));
        curl_setopt_array($curl, [
            CURLOPT_CUSTOMREQUEST => $method,
            CURLOPT_RETURNTRANSFER => true,
            CURLOPT_TIMEOUT => (int) ($this->options['timeout'] ?? 30),
        ]);
        if ($json !== null) {
            $headers[] = 'Content-Type: application/json';
            curl_setopt($curl, CURLOPT_POSTFIELDS, json_encode($json, JSON_UNESCAPED_UNICODE));
        } elseif ($form !== null) {
            curl_setopt($curl, CURLOPT_POSTFIELDS, $form);
        }
        curl_setopt($curl, CURLOPT_HTTPHEADER, $headers);
        $raw = curl_exec($curl);
        $status = $raw === false ? 0 : (int) curl_getinfo($curl, CURLINFO_RESPONSE_CODE);
        $error = $raw === false ? curl_error($curl) : null;
        curl_close($curl);

        return ['status' => $status, 'body' => $raw === false ? ['status' => false, 'message' => $error] : json_decode((string) $raw, true)];
    }

    private function authHeaders(): array
    {
        if (!empty($this->options['api_key'])) {
            return ['X-Awal-Api-Key: ' . $this->options['api_key']];
        }
        foreach (['domain', 'client_id', 'hmac_secret'] as $key) {
            if (empty($this->options[$key])) {
                throw new \InvalidArgumentException('Set api_key, or domain + client_id + hmac_secret.');
            }
        }
        $timestamp = (string) time();

        return [
            'X-Domain: ' . $this->options['domain'],
            'X-Client-ID: ' . $this->options['client_id'],
            'X-Timestamp: ' . $timestamp,
            'X-Awal-Signature-256: ' . Signatures::request($this->options['domain'], $this->options['client_id'], $timestamp, $this->options['hmac_secret']),
        ];
    }

    private function ok(array $answer): array
    {
        if ($answer['status'] < 200 || $answer['status'] >= 300 || ($answer['body']['status'] ?? false) !== true) {
            throw new \RuntimeException('AwalChat ' . $answer['status'] . ': ' . ($answer['body']['message'] ?? $answer['body']['msg'] ?? 'error'));
        }

        return $answer['body'];
    }
}
