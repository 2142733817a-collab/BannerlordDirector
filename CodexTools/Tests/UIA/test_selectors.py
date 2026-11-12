"""Pure selector policy checks. These never import UIA or operate any window."""
import importlib.util
from pathlib import Path
import unittest

SCRIPT = Path(__file__).resolve().parents[2] / "Scripts/WindowsMcp-UIA.py"
SPEC = importlib.util.spec_from_file_location("project_uia", SCRIPT)
uia = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(uia)


def node(name="Add Clip", type_id=50000, runtime_id=None):
    return {"name": name, "typeId": type_id, "runtimeId": runtime_id or [42, 9],
            "automationId": "", "processId": 123}


class SelectorTests(unittest.TestCase):
    def test_allowed_scope(self):
        self.assertTrue(uia.allowed_action(node(), "Replay Editor"))
        self.assertFalse(uia.allowed_action(node(), "Edit Mode"))
        self.assertTrue(uia.allowed_action(node("&Window", 50011), "Edit Mode"))
        self.assertTrue(uia.allowed_action(node("Show Replay Editor", 50011), ""))

    def test_unknown_and_destructive_commands_rejected(self):
        for name in ("Close", "Delete", "Save", "New", "Upload", "Send", "Render All"):
            self.assertFalse(uia.allowed_action(node(name), "Replay Editor"))
            self.assertFalse(uia.allowed_action(node(name, 50011), "Replay Editor"))
        self.assertFalse(uia.allowed_action(node("Add Clip", 50004), "Replay Editor"))

    def test_warning_confirmation_requires_exact_title(self):
        self.assertTrue(uia.allowed_action(node("确定"), "Bannerlord Animation Render"))
        self.assertFalse(uia.allowed_action(node("确定"), "Delete scene?"))
        self.assertFalse(uia.allowed_action(node("OK"), "Replay Editor"))

    def test_runtime_identity_unambiguous(self):
        original = node()
        self.assertIs(uia.unique_node([original], [42, 9]), original)
        for elements, runtime_id in (([], [42, 9]), ([original, dict(original)], [42, 9]), ([original], []), ([original], [True])):
            with self.assertRaises(ValueError):
                uia.unique_node(elements, runtime_id)

    def test_changed_control_identity_rejected(self):
        original = node()
        self.assertTrue(uia.same_identity(original, dict(original)))
        for key, value in (("name", "Close"), ("typeId", 50011), ("automationId", "other"), ("runtimeId", [42, 10]), ("processId", 456)):
            self.assertFalse(uia.same_identity(original, dict(original, **{key: value})))

    def test_timeout_bounds(self):
        self.assertEqual(uia._bounded_timeout(15), 15)
        for value in (0, 31, float("nan"), float("inf")):
            with self.assertRaises(ValueError):
                uia._bounded_timeout(value)


if __name__ == "__main__":
    unittest.main()
