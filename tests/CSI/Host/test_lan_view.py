"""Synthetic tests only. No sockets, device keys, radio or persistent database."""
import io
import json
import sqlite3
import unittest
from contextlib import redirect_stdout
from pathlib import Path
from types import ModuleType, SimpleNamespace
from unittest.mock import Mock, patch

view = ModuleType("lan_view")
path = Path(__file__).resolve().parents[3] / "src/CSI/ResearchStudio/lan_view.py"
exec(compile(path.read_bytes(), str(path), "exec"), view.__dict__)


class ViewTests(unittest.TestCase):
    def test_iq(self):
        fields = dict(iq_raw=[88, 88, 88, 88, 0, 0, 3, 4, -6, 8], first_word_invalid=True, rssi=-50)
        self.assertEqual(view.measure(fields), (7.5, -50, 2.5))
        self.assertIsNone(view.measure(dict(fields, iq_raw=[1, 2, 3, 4, 0, 0])))

    def test_admission(self):
        header = SimpleNamespace(device_id=view.PAIR[0], msg_type=1)
        radio = SimpleNamespace(CSI_OBS=1, peek_header=lambda _: header)
        advance = Mock()
        modules = {"capture": SimpleNamespace(wssec1=radio),
                   "capture.lan_storage": SimpleNamespace(advance=advance),
                   "cryptography.exceptions": SimpleNamespace(InvalidTag=RuntimeError)}
        reader = SimpleNamespace(db=sqlite3.connect(":memory:"), _authenticate=Mock())
        self.addCleanup(reader.db.close)
        with patch.dict("sys.modules", modules):
            for wrong in ("192.168.1.12", "192.168.1.13"):
                self.assertIsNone(view.admit(reader, b"", wrong))
            reader._authenticate.assert_not_called()
            reader._authenticate.side_effect = RuntimeError()
            self.assertIsNone(view.admit(reader, b"", "192.168.1.11"))
            advance.assert_not_called()
            reader._authenticate.side_effect = None
            reader._authenticate.return_value = dict(iq_raw=[3, 4], first_word_invalid=False, rssi=-45)
            self.assertEqual(view.admit(reader, b"", "192.168.1.11"), (view.PAIR[0], (5, -45, 0)))
            advance.side_effect = ValueError("replay")
            self.assertIsNone(view.admit(reader, b"", "192.168.1.11"))
            self.assertFalse(reader.db.in_transaction)

    def test_signal_gap_and_recovery(self):
        a, b = [(node, (5, -45, 0)) for node in view.PAIR]
        sock = Mock()
        sock.recvfrom.return_value = (b"", ("test", 1))
        with patch.object(view.time, "monotonic", side_effect=[0, .12, .16, .23, .35, .46, .5, .57, 4]), \
             patch.object(view, "admit", side_effect=[None, a, b, None, None, a, b, None]), \
             redirect_stdout(io.StringIO()) as output:
            view.stream(None, sock)
        row = [1, 5, -45, 0]
        self.assertEqual(list(map(json.loads, output.getvalue().splitlines())),
                         [[row, row], [None, None], [None, None], [row, row]])

    def test_pair_timeout_and_no_stale_values(self):
        first, second = [(node, (5, -45, 0)) for node in view.PAIR]
        sock = Mock()
        sock.recvfrom.return_value = (b"", ("test", 1))
        with patch.object(view.time, "monotonic", side_effect=[0, .12, .15, .23, .35, 3.24]), \
             patch.object(view, "admit", side_effect=[first, first, second, first, first]), \
             redirect_stdout(io.StringIO()) as output:
            view.stream(None, sock)
        row = [1, 5, -45, 0]
        self.assertEqual(list(map(json.loads, output.getvalue().splitlines())), [[row, row], [row, None]])


if __name__ == "__main__":
    unittest.main()
