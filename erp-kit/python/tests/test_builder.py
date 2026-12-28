"""Offline tests: python -m unittest discover -s tests   (no network)."""
import json
import pathlib
import sys
import unittest

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1]))

from awalchat_erp import (  # noqa: E402
    MappingError, build_template_request, format_value, normalize_phone, request_signature, resolve_setting,
    resolve_value, verify_webhook,
)

EXAMPLES = json.loads((pathlib.Path(__file__).resolve().parents[2] / "examples" / "template-types.json").read_text(encoding="utf-8"))["types"]


class TemplateTypes(unittest.TestCase):
    def test_every_type_builds_the_expected_request(self):
        for example in EXAMPLES:
            with self.subTest(example["id"]):
                built = build_template_request(example["listed"], example["setting"], example["document"])
                self.assertEqual(built, example["expected_request"])

    def test_authentication_sends_the_code_once(self):
        template = {"name": "login_otp", "language": "ar", "category": "AUTHENTICATION", "parameter_format": "POSITIONAL",
                    "variables": {"header": None, "body": [{"index": 1}], "buttons": [{"type": "URL", "index": 0}]}}
        setting = {"operation_code": "login_otp", "phone_number_id": "PNID", "recipient": {"phone": {"source": "field", "key": "p"}},
                   "mapping": {"header": None, "body": [{"index": 1, "source": "field", "key": "otp"}], "buttons": []}}
        built = build_template_request(template, setting, {"id": "S1", "fields": {"p": "+966 50 000 0001", "otp": "482913"}, "custom": {}})
        self.assertEqual(built["variables"], {"body": [{"index": 1, "value": "482913"}]})


class Rules(unittest.TestCase):
    def test_setting_branch_then_general_then_none(self):
        settings = [
            {"id": 1, "operation_code": "sales_invoice", "branch_id": None},
            {"id": 2, "operation_code": "sales_invoice", "branch_id": "BR-JEDDAH"},
            {"id": 3, "operation_code": "sales_invoice", "branch_id": "BR-RIYADH", "is_enabled": False},
            {"id": 4, "operation_code": "sales_invoice", "branch_id": None, "recipient_type": "employee"},
        ]
        self.assertEqual(resolve_setting(settings, "sales_invoice", "BR-JEDDAH")["id"], 2)
        self.assertEqual(resolve_setting(settings, "sales_invoice", "BR-DAMMAM")["id"], 1)
        self.assertEqual(resolve_setting(settings, "sales_invoice", "BR-RIYADH")["id"], 1)
        self.assertEqual(resolve_setting(settings, "sales_invoice", None, "employee")["id"], 4)
        self.assertIsNone(resolve_setting(settings, "payment_voucher"))

    def test_phone_and_formats(self):
        self.assertEqual(normalize_phone("+966 50 000 0001"), "966500000001")
        self.assertEqual(normalize_phone("00966500000001"), "966500000001")
        self.assertIsNone(normalize_phone("12345"))
        self.assertEqual(format_value("12450.5", {"format": "money", "currency": "SAR"}), "12,450.50 SAR")
        self.assertEqual(format_value("3.456", {"format": "number", "decimals": 2}), "3.46")
        self.assertEqual(format_value("2026-12-28T10:00:00", {"format": "date", "pattern": "dd/MM/yyyy"}), "28/12/2026")
        with self.assertRaises(MappingError):
            resolve_value({"source": "field", "key": "missing"}, {"id": "D1", "fields": {}, "custom": {}})

    def test_signatures(self):
        self.assertEqual(request_signature("erp.example.com", "8b1f2c3d-0000-4000-8000-00000000abcd", "1767225600", "test-secret"),
                         "895dd1bb34b58cca6e867e2afca3b5b101006c37c241dacea82bac2a6ba30662")
        header = "v1=139e2680593dd9ca78de27697bf754909a819a775e15893688abb890571a885b"
        self.assertTrue(verify_webhook("whsec-test", "1767225600", '{"event":"message.status_changed"}', header, 0))
        self.assertFalse(verify_webhook("whsec-test", "1767225600", '{"event":"message.status_changed"} ', header, 0))


if __name__ == "__main__":
    unittest.main()
