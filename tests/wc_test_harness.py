"""Shared helpers for the WallpaperChanger --test-mode suite.

Standard library only (Python 3.10+).  Every test process runs with its own
temporary root, loopback port and sandbox directory; nothing in here touches
the real configuration, wallpaper, startup folder or registry.
"""
from __future__ import annotations

import json
import os
import re
import shutil
import socket
import struct
import subprocess
import sys
import tempfile
import time
import zlib
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parent.parent
DEFAULT_EXE = (
    REPO_ROOT
    / "native"
    / "WallpaperChanger"
    / "bin"
    / "Debug"
    / "net8.0-windows"
    / "win-x64"
    / "WallpaperChanger.exe"
)

CREATE_NO_WINDOW = 0x08000000 if os.name == "nt" else 0


def get_exe() -> Path:
    return Path(os.environ.get("WC_EXE", str(DEFAULT_EXE)))


def make_png(path, width=64, height=36, color=(200, 80, 40)) -> Path:
    """Write a tiny valid 8-bit RGB PNG using only the standard library."""
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    row = b"\x00" + bytes(color) * width
    raw = row * height

    def chunk(kind: bytes, data: bytes) -> bytes:
        return (
            struct.pack(">I", len(data))
            + kind
            + data
            + struct.pack(">I", zlib.crc32(kind + data) & 0xFFFFFFFF)
        )

    png = (
        b"\x89PNG\r\n\x1a\n"
        + chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 2, 0, 0, 0))
        + chunk(b"IDAT", zlib.compress(raw))
        + chunk(b"IEND", b"")
    )
    path.write_bytes(png)
    return path


def write_seed(path, text=None, lines=None, encoding="utf-8") -> Path:
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    if text is None:
        text = "\r\n".join(lines or []) + "\r\n"
    path.write_bytes(text.encode(encoding))
    return path


def baseline_seed(extra=None):
    lines = [
        "language=zh",
        "theme=light",
        "interval_minutes=10",
        "style=Fill",
        "rotate_order=0",
        "rotation_paused=0",
        "auto_start=0",
        "autostart_minimized=1",
        "check_updates=0",
        "recursive=1",
        "sort=0",
        "hotkey=-1",
        "hotkey_prev=-1",
    ]
    if extra:
        lines.extend(extra)
    return "\r\n".join(lines) + "\r\n"


class HttpResponse:
    def __init__(self, status=None, reason="", headers=None, body=b"", raw=b""):
        self.status = status
        self.reason = reason
        self.headers = headers or {}
        self.body = body
        self.raw = raw
        self.json = None
        if body:
            try:
                self.json = json.loads(body.decode("utf-8"))
            except Exception:
                self.json = None

    def header(self, name, default=None):
        return self.headers.get(name.lower(), default)


def parse_http_response(data: bytes) -> HttpResponse:
    sep = data.find(b"\r\n\r\n")
    if sep < 0:
        return HttpResponse(raw=data)
    head = data[:sep].decode("iso-8859-1")
    body = data[sep + 4 :]
    lines = head.split("\r\n")
    parts = lines[0].split(" ", 2)
    status = int(parts[1]) if len(parts) > 1 and parts[1].isdigit() else None
    reason = parts[2] if len(parts) > 2 else ""
    headers = {}
    for line in lines[1:]:
        if ":" in line:
            k, v = line.split(":", 1)
            headers[k.strip().lower()] = v.strip()
    return HttpResponse(status, reason, headers, body, data)


def raw_http(port, raw: bytes, timeout=10.0) -> HttpResponse:
    with socket.create_connection(("127.0.0.1", port), timeout=timeout) as s:
        s.settimeout(timeout)
        s.sendall(raw)
        chunks = []
        while True:
            try:
                b = s.recv(65536)
            except socket.timeout:
                break
            except ConnectionResetError:
                break
            if not b:
                break
            chunks.append(b)
    return parse_http_response(b"".join(chunks))


def build_request(method, path, token=None, body=None, headers=None, content_type_json=True):
    hdrs = {}
    if token is not None:
        hdrs["Authorization"] = "Bearer " + token
    data = None
    if body is not None:
        if isinstance(body, (dict, list)):
            data = json.dumps(body, ensure_ascii=False).encode("utf-8")
            if content_type_json:
                hdrs["Content-Type"] = "application/json"
        elif isinstance(body, str):
            data = body.encode("utf-8")
        else:
            data = bytes(body)
        if data is not None and content_type_json and "Content-Type" not in hdrs:
            hdrs["Content-Type"] = "application/json"
    if headers:
        for k, v in headers.items():
            # Replace any case-insensitive duplicate.
            for existing in list(hdrs):
                if existing.lower() == k.lower():
                    del hdrs[existing]
            if v is not None:
                hdrs[k] = v
    if data is not None and not any(k.lower() == "content-length" for k in hdrs):
        hdrs["Content-Length"] = str(len(data))
    lines = [
        f"{method} {path} HTTP/1.1",
        "Host: 127.0.0.1",
        "Connection: close",
    ]
    for k, v in hdrs.items():
        lines.append(f"{k}: {v}")
    raw = ("\r\n".join(lines) + "\r\n\r\n").encode("utf-8") + (data or b"")
    return raw


def http_request(port, method, path, token=None, body=None, headers=None, timeout=15.0):
    return raw_http(
        port,
        build_request(method, path, token=token, body=body, headers=headers),
        timeout=timeout,
    )


def run_cli(exe, args, timeout=5.0, cwd=None, env=None):
    cmd = [str(exe)] + list(args)
    run_env = os.environ.copy()
    if env:
        run_env.update(env)
    try:
        return subprocess.run(
            cmd,
            cwd=str(cwd) if cwd else None,
            env=run_env,
            stdin=subprocess.DEVNULL,
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
            timeout=timeout,
            creationflags=CREATE_NO_WINDOW,
        )
    except subprocess.TimeoutExpired as exc:
        return subprocess.CompletedProcess(cmd, -999, exc.stdout or b"", exc.stderr or b"")


def ready_timeout_default():
    return float(os.environ.get("WC_READY_TIMEOUT", "10"))


class TestProcess:
    """Starts WallpaperChanger.exe --test-mode in an isolated temp directory."""

    def __init__(
        self,
        seed_text=None,
        fixtures_dir=None,
        port=0,
        max_runtime_ms=None,
        extra_args=None,
        exe=None,
        ready_timeout=None,
        sandbox_root=None,
        seed_path=None,
        scenes_seed=None,
        expect_ready=True,
        env=None,
    ):
        self.exe = Path(exe or get_exe())
        self.tmp = Path(tempfile.mkdtemp(prefix="wc-testrun-"))
        self.ready_file = self.tmp / "ready.json"
        self.sandbox_root = Path(sandbox_root or (self.tmp / "sandboxes"))
        self.sandbox_root.mkdir(parents=True, exist_ok=True)
        self.fixtures_dir = Path(fixtures_dir) if fixtures_dir else None
        self.seed_file = None
        self.proc = None
        self.ready = None
        self.token = None
        self.port = None
        self.data_dir = None
        self.started_at = None
        self._cleaned = False

        args = [
            str(self.exe),
            "--test-mode",
            "--test-ready-file",
            str(self.ready_file),
            "--test-sandbox-root",
            str(self.sandbox_root),
        ]
        if seed_path is not None:
            self.seed_file = Path(seed_path)
            args += ["--test-seed-ini", str(self.seed_file)]
        elif seed_text is not None:
            self.seed_file = write_seed(self.tmp / "seed.ini", seed_text)
            args += ["--test-seed-ini", str(self.seed_file)]
        if scenes_seed is not None:
            scenes_seed = Path(scenes_seed).resolve()
            args += ["--test-seed-scenes", str(scenes_seed)]
        if self.fixtures_dir is not None:
            args += ["--test-fixtures-dir", str(self.fixtures_dir)]
        if port:
            args += ["--test-port", str(port)]
        if max_runtime_ms is not None:
            args += ["--test-max-runtime-ms", str(max_runtime_ms)]
        if extra_args:
            args += [str(a) for a in extra_args]

        run_env = os.environ.copy()
        if env:
            run_env.update(env)
        self.proc = subprocess.Popen(
            args,
            cwd=str(self.tmp),
            env=run_env,
            stdin=subprocess.DEVNULL,
            stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL,
            creationflags=CREATE_NO_WINDOW,
        )
        self.started_at = time.time()
        if expect_ready:
            timeout = ready_timeout if ready_timeout is not None else ready_timeout_default()
            self._wait_ready(timeout)

    def _wait_ready(self, timeout):
        deadline = time.time() + timeout
        while time.time() < deadline:
            if self.ready_file.exists():
                try:
                    raw = self.ready_file.read_bytes()
                    self.ready = json.loads(raw.decode("utf-8"))
                except Exception:
                    time.sleep(0.02)
                    continue
                self.token = self.ready.get("token")
                self.port = int(self.ready.get("port"))
                self.data_dir = Path(self.ready.get("dataDir"))
                return
            if self.proc.poll() is not None:
                break
            time.sleep(0.005)
        code = self.proc.poll()
        raise RuntimeError(
            f"test process did not become ready (exit={code}, ready_exists={self.ready_file.exists()})"
        )

    # ---- HTTP helpers -------------------------------------------------
    def request(self, method, path, token=None, body=None, headers=None, timeout=15.0, auth=True):
        tok = self.token if (token is None and auth) else token
        return http_request(
            self.port, method, path, token=tok, body=body, headers=headers, timeout=timeout
        )

    def health(self, token=None):
        return self.request("GET", "/v1/health", token=token)

    def state(self, query="", token=None, timeout=15.0):
        path = "/v1/state" + (("?" + query) if query else "")
        return self.request("GET", path, token=token, timeout=timeout)

    def action(self, name, args=None, wait_ms=None, token=None, timeout=40.0):
        query = f"?waitMs={wait_ms}" if wait_ms is not None else ""
        payload = {"name": name}
        if args is not None:
            payload["args"] = args
        return self.request(
            "POST", "/v1/actions" + query, token=token, body=payload, timeout=timeout
        )

    def action_status(self, action_id, token=None):
        return self.request("GET", f"/v1/actions/{action_id}", token=token)

    def shutdown_request(self):
        return self.request("POST", "/v1/shutdown", body=b"")

    def shutdown(self, timeout=10.0):
        if self.proc.poll() is None:
            try:
                self.shutdown_request()
            except Exception:
                pass
            try:
                self.proc.wait(timeout=timeout)
            except subprocess.TimeoutExpired:
                pass
        return self.proc.poll()

    def wait_exit(self, timeout=10.0):
        try:
            return self.proc.wait(timeout=timeout)
        except subprocess.TimeoutExpired:
            return None

    def kill_forced(self):
        if self.proc.poll() is None:
            try:
                self.proc.kill()
            except Exception:
                pass
            try:
                self.proc.wait(timeout=5)
            except Exception:
                pass

    # ---- sandbox helpers ----------------------------------------------
    def ini_path(self):
        return Path(self.data_dir) / "WallpaperChanger.ini"

    def read_ini(self):
        return self.ini_path().read_text(encoding="utf-8")

    def log_path(self):
        return Path(self.data_dir) / "WallpaperChanger.log"

    def read_log(self):
        p = self.log_path()
        return p.read_text(encoding="utf-8", errors="replace") if p.exists() else ""

    def sandbox_exists(self):
        return bool(self.data_dir and Path(self.data_dir).exists())

    def ready_exists(self):
        return self.ready_file.exists()

    def sandbox_dirs(self):
        return [p.name for p in self.sandbox_root.iterdir()] if self.sandbox_root.exists() else []

    def cleanup(self):
        if self._cleaned:
            return
        self._cleaned = True
        if self.proc is not None and self.proc.poll() is None:
            self.kill_forced()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def __enter__(self):
        return self

    def __exit__(self, exc_type, exc, tb):
        try:
            if self.proc.poll() is None:
                self.shutdown()
        finally:
            self.cleanup()
        return False


# ---- system inspection helpers (used by isolation tests) ----------------

def get_process_windows(pid):
    """Return [(hwnd, visible, title)] for top-level windows of a PID."""
    import ctypes
    from ctypes import wintypes

    user32 = ctypes.windll.user32
    result = []

    @ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)
    def enum_proc(hwnd, lparam):
        owner = wintypes.DWORD()
        user32.GetWindowThreadProcessId(hwnd, ctypes.byref(owner))
        if owner.value == pid:
            visible = bool(user32.IsWindowVisible(hwnd))
            length = user32.GetWindowTextLengthW(hwnd)
            buf = ctypes.create_unicode_buffer(length + 1)
            user32.GetWindowTextW(hwnd, buf, length + 1)
            result.append((int(hwnd), visible, buf.value))
        return True

    user32.EnumWindows(enum_proc, 0)
    return result


def get_foreground_window():
    import ctypes

    return int(ctypes.windll.user32.GetForegroundWindow())


def get_cursor_pos():
    import ctypes
    from ctypes import wintypes

    pt = wintypes.POINT()
    ctypes.windll.user32.GetCursorPos(ctypes.byref(pt))
    return (pt.x, pt.y)


def process_netstat_lines(pid):
    """Return netstat -ano lines whose owning PID matches."""
    try:
        out = subprocess.run(
            ["netstat", "-ano", "-p", "tcp"],
            capture_output=True,
            text=True,
            timeout=10,
            creationflags=CREATE_NO_WINDOW,
        ).stdout
    except Exception:
        return []
    lines = []
    for line in out.splitlines():
        parts = line.split()
        if len(parts) >= 5 and parts[-1] == str(pid):
            lines.append(line.strip())
    return lines


def pid_listening(pid):
    for line in process_netstat_lines(pid):
        upper = line.upper()
        if "LISTENING" in upper:
            return True
    return False


def tcp_port_open(port, host="127.0.0.1", timeout=0.5):
    try:
        with socket.create_connection((host, port), timeout=timeout):
            return True
    except OSError:
        return False


def wait_until(predicate, timeout=5.0, interval=0.03):
    deadline = time.time() + timeout
    last = None
    while time.time() < deadline:
        last = predicate()
        if last:
            return last
        time.sleep(interval)
    return last


def poll_action(proc, action_id, timeout=10.0, interval=0.05):
    deadline = time.time() + timeout
    last = None
    while time.time() < deadline:
        r = proc.action_status(action_id)
        last = r
        if r.status == 200 and r.json:
            st = r.json.get("action", {}).get("status")
            if st in ("completed", "failed"):
                return r
        time.sleep(interval)
    return last


def poll_state(proc, predicate, timeout=10.0, interval=0.05):
    deadline = time.time() + timeout
    last = None
    while time.time() < deadline:
        r = proc.state()
        last = r
        if r.status == 200 and r.json and predicate(r.json):
            return r
        time.sleep(interval)
    return last


def long_path(path):
    """Return the long (non-8.3) form of an existing path on Windows."""
    p = str(path)
    if os.name == "nt":
        try:
            import ctypes

            buf = ctypes.create_unicode_buffer(32768)
            n = ctypes.windll.kernel32.GetLongPathNameW(p, buf, 32768)
            if 0 < n < 32768:
                return Path(buf.value)
        except Exception:
            pass
    return Path(p)


def copy_exe_dir(src_exe, dst_dir):
    """Copy the whole output directory so an old exe cannot write next to the real build."""
    src = Path(src_exe)
    dst = Path(dst_dir)
    dst.mkdir(parents=True, exist_ok=True)
    for p in src.parent.iterdir():
        if p.is_file():
            shutil.copy2(p, dst / p.name)
    return dst / src.name


def single_instance_mutex_exists():
    """True when a normal WallpaperChanger instance holds the single-instance mutex."""
    if os.name != "nt":
        return False
    import ctypes

    k = ctypes.windll.kernel32
    k.OpenMutexW.restype = ctypes.c_void_p
    k.OpenMutexW.argtypes = [ctypes.c_ulong, ctypes.c_int, ctypes.c_wchar_p]
    handle = k.OpenMutexW(0x00100000, False, "Local\\WallpaperChanger_SingleInstance")
    if handle:
        k.CloseHandle(ctypes.c_void_p(handle))
        return True
    return False


def copy_release_exe(src_exe, dst_dir):
    """Copy a published Release exe into an isolated working directory."""
    src = Path(src_exe)
    dst = Path(dst_dir)
    dst.mkdir(parents=True, exist_ok=True)
    target = dst / src.name
    shutil.copy2(src, target)
    return target


def start_normal_process(exe, args=(), cwd=None):
    """Start the app in normal (non-test) mode without capturing a console."""
    return subprocess.Popen(
        [str(exe)] + [str(a) for a in args],
        cwd=str(cwd) if cwd else None,
        stdin=subprocess.DEVNULL,
        stdout=subprocess.DEVNULL,
        stderr=subprocess.DEVNULL,
        creationflags=CREATE_NO_WINDOW,
    )
