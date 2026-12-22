"""T1 contract tests: CLI/exit codes, sandbox, ready file, auth, health, shutdown, limits."""
import json
import os
import re
import socket
import tempfile
import time
import unittest
from pathlib import Path

from tests import wc_test_harness as h


def error_code(resp):
    if resp is None or not resp.json:
        return None
    return (resp.json.get("error") or {}).get("code")


class ContractTests(unittest.TestCase):
    def test_requires_ready_file_and_absolute_paths(self):
        exe = h.get_exe()
        tmp = Path(tempfile.mkdtemp(prefix="wc-cli-"))
        try:
            sample_ready = tmp / "ready.json"
            cases = [
                (["--test-mode"], 2),
                (["--test-mode", "--test-sandbox-root", str(tmp)], 2),
                (["--test-mode", "--test-ready-file", "relative-ready.json"], 2),
                (["--test-mode", "--test-ready-file", str(sample_ready), "--test-seed-ini", "rel.ini"], 2),
                (["--test-mode", "--test-ready-file", str(sample_ready), "--test-fixtures-dir", "rel-dir"], 2),
                (["--test-mode", "--test-ready-file", str(sample_ready), "--test-sandbox-root", "rel-sandbox"], 2),
                (["--test-mode", "--test-ready-file", str(sample_ready), "--test-port", "70000"], 2),
                (["--test-mode", "--test-ready-file", str(sample_ready), "--test-port", "abc"], 2),
                (["--test-mode", "--test-ready-file", str(sample_ready), "--test-max-runtime-ms", "999"], 2),
                (["--test-mode", "--test-ready-file", str(sample_ready), "--test-max-runtime-ms", "3600001"], 2),
                (["--test-mode", "--test-ready-file", str(sample_ready), "--test-bogus", "1"], 2),
                (
                    [
                        "--test-mode",
                        "--test-ready-file",
                        str(sample_ready),
                        "--test-ready-file",
                        str(tmp / "other.json"),
                    ],
                    2,
                ),
                (["--test-mode", "--test-ready-file", str(sample_ready), "stray"], 2),
                (["--test-mode", "--test-ready-file"], 2),
            ]
            for args, expected in cases:
                with self.subTest(args=args):
                    r = h.run_cli(exe, args, timeout=5, cwd=tmp)
                    self.assertEqual(r.returncode, expected, f"args={args} out={r.stdout!r} err={r.stderr!r}")
                    self.assertFalse(sample_ready.exists())
        finally:
            import shutil

            shutil.rmtree(tmp, ignore_errors=True)

    def test_existing_ready_file_and_bad_seed_exit_3(self):
        exe = h.get_exe()
        tmp = Path(tempfile.mkdtemp(prefix="wc-precond-"))
        try:
            sandbox_root = tmp / "sandboxes"
            sandbox_root.mkdir()

            # 1) ready file already exists -> 3 and the file is not touched.
            ready = tmp / "exists.json"
            ready.write_text("KEEP", encoding="utf-8")
            r = h.run_cli(
                exe,
                [
                    "--test-mode",
                    "--test-ready-file",
                    str(ready),
                    "--test-sandbox-root",
                    str(sandbox_root),
                ],
                timeout=5,
                cwd=tmp,
            )
            self.assertEqual(r.returncode, 3)
            self.assertEqual(ready.read_text(encoding="utf-8"), "KEEP")
            self.assertEqual(list(sandbox_root.iterdir()), [])

            # 2) seed file missing -> 3, no ready file, sandbox cleaned.
            ready2 = tmp / "ready2.json"
            r = h.run_cli(
                exe,
                [
                    "--test-mode",
                    "--test-ready-file",
                    str(ready2),
                    "--test-sandbox-root",
                    str(sandbox_root),
                    "--test-seed-ini",
                    str(tmp / "missing.ini"),
                ],
                timeout=5,
                cwd=tmp,
            )
            self.assertEqual(r.returncode, 3)
            self.assertFalse(ready2.exists())
            self.assertEqual(list(sandbox_root.iterdir()), [])

            # 3) fixtures dir missing -> 3.
            ready3 = tmp / "ready3.json"
            r = h.run_cli(
                exe,
                [
                    "--test-mode",
                    "--test-ready-file",
                    str(ready3),
                    "--test-sandbox-root",
                    str(sandbox_root),
                    "--test-fixtures-dir",
                    str(tmp / "no-such-fixtures"),
                ],
                timeout=5,
                cwd=tmp,
            )
            self.assertEqual(r.returncode, 3)
            self.assertFalse(ready3.exists())
            self.assertEqual(list(sandbox_root.iterdir()), [])

            # 4) sandbox root missing -> 3.
            ready4 = tmp / "ready4.json"
            r = h.run_cli(
                exe,
                [
                    "--test-mode",
                    "--test-ready-file",
                    str(ready4),
                    "--test-sandbox-root",
                    str(tmp / "no-such-root"),
                ],
                timeout=5,
                cwd=tmp,
            )
            self.assertEqual(r.returncode, 3)
            self.assertFalse(ready4.exists())

            # 5) ready parent directory missing -> 3.
            r = h.run_cli(
                exe,
                [
                    "--test-mode",
                    "--test-ready-file",
                    str(tmp / "no-such-parent" / "ready.json"),
                    "--test-sandbox-root",
                    str(sandbox_root),
                ],
                timeout=5,
                cwd=tmp,
            )
            self.assertEqual(r.returncode, 3)
            self.assertEqual(list(sandbox_root.iterdir()), [])

            # 6) seed > 1 MiB -> 3.
            big_seed = tmp / "big.ini"
            big_seed.write_bytes(b"a" * (1024 * 1024 + 1))
            ready6 = tmp / "ready6.json"
            r = h.run_cli(
                exe,
                [
                    "--test-mode",
                    "--test-ready-file",
                    str(ready6),
                    "--test-sandbox-root",
                    str(sandbox_root),
                    "--test-seed-ini",
                    str(big_seed),
                ],
                timeout=5,
                cwd=tmp,
            )
            self.assertEqual(r.returncode, 3)
            self.assertFalse(ready6.exists())
            self.assertEqual(list(sandbox_root.iterdir()), [])
        finally:
            import shutil

            shutil.rmtree(tmp, ignore_errors=True)

    def test_ready_schema_health_auth_and_shutdown(self):
        with h.TestProcess() as tp:
            raw = tp.ready_file.read_bytes()
            self.assertFalse(raw.startswith(b"\xef\xbb\xbf"), "ready file must be UTF-8 without BOM")
            text = raw.decode("utf-8")
            self.assertIn('"protocol":1', text.replace(" ", ""))
            ready = tp.ready
            self.assertEqual(ready["protocol"], 1)
            self.assertEqual(ready["pid"], tp.proc.pid)
            self.assertIsInstance(ready["port"], int)
            self.assertTrue(1 <= ready["port"] <= 65535)
            self.assertRegex(ready["token"], r"^[0-9a-f]{64}$")
            data_dir = Path(ready["dataDir"])
            self.assertTrue(data_dir.is_absolute())
            self.assertTrue(data_dir.is_dir())
            self.assertEqual(data_dir.parent.resolve(), tp.sandbox_root.resolve())
            self.assertRegex(data_dir.name, r"^wc-test-\d+-[0-9a-f]{8}$")
            self.assertTrue((data_dir / ".wc-test-sandbox").is_file())
            self.assertTrue((data_dir / "WallpaperChanger.ini").is_file())
            self.assertIsNone(ready["fixturesDir"])
            self.assertTrue(ready["version"])
            self.assertRegex(ready["startedAt"], r"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?Z$")

            # --- auth failures
            for label, resp in [
                ("no token", tp.request("GET", "/v1/health", auth=False)),
                ("wrong token", tp.request("GET", "/v1/health", token="0" * 64, auth=False)),
                ("basic scheme", tp.request("GET", "/v1/health", headers={"Authorization": "Basic " + ready["token"]}, auth=False)),
                ("malformed auth", tp.request("GET", "/v1/health", headers={"Authorization": "Bearer"}, auth=False)),
                ("url token no header", tp.request("GET", "/v1/health?token=" + ready["token"], auth=False)),
                ("url token with header", tp.request("GET", "/v1/health?token=" + ready["token"])),
            ]:
                with self.subTest(label=label):
                    self.assertEqual(resp.status, 401, f"{label}: {resp.raw!r}")
                    self.assertEqual(error_code(resp), "unauthorized")
                    self.assertNotIn(ready["token"].encode(), resp.raw)

            # --- health success
            r = tp.request("GET", "/v1/health")
            self.assertEqual(r.status, 200, r.raw)
            self.assertIs(r.json["ok"], True)
            self.assertEqual(r.json["protocol"], 1)
            self.assertEqual(r.json["pid"], tp.proc.pid)
            self.assertEqual(r.json["version"], ready["version"])
            self.assertIsInstance(r.json["uiAttached"], bool)
            self.assertEqual(r.header("content-type"), "application/json; charset=utf-8")
            self.assertEqual(r.header("cache-control"), "no-store")
            self.assertEqual(r.header("x-content-type-options"), "nosniff")
            self.assertIsNone(r.header("access-control-allow-origin"))
            self.assertNotIn(ready["token"].encode(), r.raw)

            # --- shutdown requires auth; wrong auth does not stop the process
            r = tp.request("POST", "/v1/shutdown", auth=False, body=b"")
            self.assertEqual(r.status, 401)
            self.assertEqual(error_code(r), "unauthorized")
            self.assertIsNone(tp.proc.poll())
            self.assertTrue(tp.ready_exists())

            port = tp.port
            r = tp.shutdown_request()
            self.assertEqual(r.status, 200, r.raw)
            self.assertEqual(r.json, {"ok": True, "shuttingDown": True})
            code = tp.proc.wait(timeout=8)
            self.assertEqual(code, 0)
            self.assertFalse(tp.ready_exists(), "ready file must be deleted on clean exit")
            self.assertFalse(tp.sandbox_exists(), "sandbox must be deleted on clean exit")
            self.assertEqual(tp.sandbox_dirs(), [])
            self.assertFalse(h.tcp_port_open(port, timeout=0.3))

    def test_bad_methods_and_body_limits(self):
        with h.TestProcess() as tp:
            r = tp.request("GET", "/v1/shutdown")
            self.assertEqual(r.status, 405)
            self.assertEqual(error_code(r), "method_not_allowed")
            self.assertEqual(r.header("allow"), "POST")

            r = tp.request("POST", "/v1/health", body={})
            self.assertEqual(r.status, 405)
            self.assertEqual(error_code(r), "method_not_allowed")
            self.assertEqual(r.header("allow"), "GET")

            r = tp.request("PUT", "/v1/state", body={})
            self.assertEqual(r.status, 405)
            self.assertEqual(error_code(r), "method_not_allowed")
            self.assertEqual(r.header("allow"), "GET")

            r = tp.request("GET", "/v1/nope")
            self.assertEqual(r.status, 404)
            self.assertEqual(error_code(r), "not_found")

            # 415: POST without a JSON content type
            r = tp.request("POST", "/v1/actions", body='{"name":"x"}', headers={"Content-Type": "text/plain"})
            self.assertEqual(r.status, 415, r.raw)
            self.assertEqual(error_code(r), "unsupported_media_type")

            # 415: missing content type
            raw = (
                "POST /v1/actions HTTP/1.1\r\nHost: 127.0.0.1\r\n"
                f"Authorization: Bearer {tp.token}\r\nContent-Length: 2\r\n\r\n{{}}"
            ).encode()
            r = h.raw_http(tp.port, raw)
            self.assertEqual(r.status, 415, r.raw)
            self.assertEqual(error_code(r), "unsupported_media_type")

            # 400: missing Content-Length on POST
            raw = (
                "POST /v1/actions HTTP/1.1\r\nHost: 127.0.0.1\r\n"
                f"Authorization: Bearer {tp.token}\r\nContent-Type: application/json\r\n\r\n"
            ).encode()
            r = h.raw_http(tp.port, raw)
            self.assertEqual(r.status, 400, r.raw)
            self.assertEqual(error_code(r), "bad_request")

            # 400 bad_json
            r = tp.request("POST", "/v1/actions", body="{not json")
            self.assertEqual(r.status, 400, r.raw)
            self.assertEqual(error_code(r), "bad_json")

            # 400: chunked transfer encoding is rejected
            raw = (
                "POST /v1/actions HTTP/1.1\r\nHost: 127.0.0.1\r\n"
                f"Authorization: Bearer {tp.token}\r\n"
                "Content-Type: application/json\r\nTransfer-Encoding: chunked\r\n\r\n"
                "2\r\n{}\r\n0\r\n\r\n"
            ).encode()
            r = h.raw_http(tp.port, raw)
            self.assertEqual(r.status, 400, r.raw)
            self.assertEqual(error_code(r), "bad_request")

            # 413 payload_too_large (server must refuse on the header alone)
            r = tp.request(
                "POST",
                "/v1/actions",
                body=None,
                headers={"Content-Length": "70000", "Content-Type": "application/json"},
            )
            self.assertEqual(r.status, 413, r.raw)
            self.assertEqual(error_code(r), "payload_too_large")

            # 400: request line > 8 KiB
            long_path = "/" + "a" * 9000
            raw = (
                f"GET {long_path} HTTP/1.1\r\nHost: 127.0.0.1\r\n"
                f"Authorization: Bearer {tp.token}\r\n\r\n"
            ).encode()
            r = h.raw_http(tp.port, raw)
            self.assertEqual(r.status, 400, r.raw)
            self.assertEqual(error_code(r), "bad_request")

            # 400: headers > 16 KiB
            raw = (
                "GET /v1/health HTTP/1.1\r\nHost: 127.0.0.1\r\n"
                f"Authorization: Bearer {tp.token}\r\n"
                "X-Big: " + "a" * 17000 + "\r\n\r\n"
            ).encode()
            r = h.raw_http(tp.port, raw)
            self.assertEqual(r.status, 400, r.raw)
            self.assertEqual(error_code(r), "bad_request")

            # 400: malformed request line
            r = h.raw_http(tp.port, b"NOT-LINE\r\n\r\n")
            self.assertEqual(r.status, 400, r.raw)
            self.assertEqual(error_code(r), "bad_request")

            # still alive after all the bad requests
            self.assertEqual(tp.health().status, 200)

    def test_concurrent_connection_limit_returns_503(self):
        with h.TestProcess() as tp:
            slow = []
            try:
                for _ in range(8):
                    s = socket.create_connection(("127.0.0.1", tp.port), timeout=3)
                    s.settimeout(3)
                    s.sendall(b"GET /v1/health HTTP/1.1\r\nHost: 127.0.0.1\r\n")
                    slow.append(s)
                # Give the accept loop time to pick all eight up.
                time.sleep(0.35)
                r = tp.health()
                self.assertEqual(r.status, 503, r.raw)
                self.assertEqual(error_code(r), "server_busy")
            finally:
                for s in slow:
                    try:
                        s.close()
                    except Exception:
                        pass
            # Once the slow connections are gone a normal request succeeds.
            deadline = time.time() + 5
            last = None
            while time.time() < deadline:
                last = tp.health()
                if last.status == 200:
                    break
                time.sleep(0.1)
            self.assertEqual(last.status, 200, last.raw)


if __name__ == "__main__":
    unittest.main()
