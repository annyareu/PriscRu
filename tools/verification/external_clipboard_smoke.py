#!/usr/bin/env python3
"""Windows x64, disposable GitHub-hosted CI only. No personal desktop or clipboard.
python tools/verification/external_clipboard_smoke.py --package publish --disposable-runner
0: passed with real foreground input, 1: failure, 77: required platform/session unavailable.
No calls to Telegram, no window messages faking a paste. Tests the packaged native hook
and separately the actual packaged tray app. A delayed synthetic text owner detects background
text-data requests, not metadata queries or opens without GetClipboardData. It cannot identify
the cause of an earlier Telegram message or validate the managed editor.
"""
import argparse
import ctypes as C
from ctypes import wintypes as W
import json
import multiprocessing as mp
import os
from pathlib import Path
import sys
import subprocess
import time
import re
import uuid
from types import SimpleNamespace


TEXT = "Ёж, съешь ещё этих мягких булок… 💬"
V, C_KEY, X, CTRL = 0x56, 0x43, 0x58, 0xA2
NATIVE_CASES = ["no-hook control", "running", "preheld Ctrl before hook", "preheld Ctrl + assignment"]
PRODUCT_CASES = ["packaged tray: idle delayed text untouched, Ctrl+V/C/X",
                 "packaged tray: preheld Ctrl across startup, Ctrl+V/C/X"]
SCOPE = "native hook and packaged tray app, separate foreground Windows EDIT"
KEY_V, CONTROL = 65, 2  # prisc_hotkeys Key::V, Modifiers::CONTROL, not Win32 virtual keys
STARTUP_PREFIX = "[clipboard-acceptance-startup-v1]"
STARTUP_FLAGS = ("auto", "tray", "recentV", "colorC", "imageX")
STAGE_PREFIX = "[clipboard-acceptance-stage-v1]"
STARTUP_STAGES = ["mutex", "settings", "hotkeys", "tray", "processor"]
STAGE_RE = re.compile(r"nonce=([0-9a-f]{32}) pid=([1-9][0-9]*) stage=([a-z]+)")
STARTUP_RE = re.compile(r"nonce=([0-9a-f]{32}) pid=([1-9][0-9]*) " +
                        " ".join(name + r"=([01])" for name in STARTUP_FLAGS))


def startup_marker(text, nonce, pid):
    """Only an intact marker with this process's fresh nonce can grant readiness."""
    matching = []
    for line in text.splitlines(keepends=True):
        # AppLog may be writing concurrently. Only a complete record can be
        # parsed, not the last partial line of a valid startup marker.
        if not line.endswith("\n") or STARTUP_PREFIX not in line:
            continue
        payload = line.split(STARTUP_PREFIX, 1)[1].strip()
        if not payload.startswith("nonce=" + nonce + " "):
            continue
        m = STARTUP_RE.fullmatch(payload)
        require(m is not None, "malformed packaged startup proof")
        require(int(m[2]) == pid, "startup proof PID does not match packaged process")
        matching.append({"nonce": m[1], "pid": int(m[2]),
                         **{name: m[i + 3] == "1" for i, name in enumerate(STARTUP_FLAGS)}})
    require(len(matching) <= 1, "duplicate packaged startup proof")
    return matching[0] if matching else None


def startup_stages(text, nonce, pid):
    stages = []
    for line in text.splitlines(keepends=True):
        if not line.endswith("\n"):
            continue
        # The final marker must FOLLOW all five milestones in the real log.
        # Stages written after it cannot retroactively authorize that marker.
        if STARTUP_PREFIX in line and line.split(STARTUP_PREFIX, 1)[1].strip().startswith("nonce=" + nonce + " "):
            break
        if STAGE_PREFIX not in line:
            continue
        payload = line.split(STAGE_PREFIX, 1)[1].strip()
        if not payload.startswith("nonce=" + nonce + " "):
            continue
        m = STAGE_RE.fullmatch(payload)
        require(m is not None and int(m[2]) == pid, "invalid packaged startup stage")
        stages.append(m[3])
    return stages


def startup_ready(marker):
    return marker is not None and all(marker.get(name) is True for name in STARTUP_FLAGS)


def validate_shell_rect(rect):
    require(isinstance(rect, dict) and rect.get("status") in ("rect_available", "not_proven"),
            "shell rectangle diagnostic missing")
    if "error" in rect:
        require(set(rect) == {"status", "error"} and rect["status"] == "not_proven" and
                isinstance(rect["error"], str) and bool(rect["error"].strip()),
                "invalid shell rectangle diagnostic error")
        return
    require(set(rect) == {"status", "taskbar_window_present", "attempts"} and
            type(rect["taskbar_window_present"]) is bool and isinstance(rect["attempts"], list),
            "incomplete shell rectangle diagnostic")
    for attempt in rect["attempts"]:
        require(isinstance(attempt, dict) and set(attempt) == {"hwnd", "hresult"} and
                isinstance(attempt["hwnd"], str) and re.fullmatch(r"0x[0-9a-f]+", attempt["hwnd"]) and
                int(attempt["hwnd"], 16) > 0 and type(attempt["hresult"]) is int and
                -2**31 <= attempt["hresult"] < 2**31,
                "invalid shell rectangle HWND/HRESULT diagnostic")
    require((rect["status"] == "rect_available") == any(a["hresult"] == 0 for a in rect["attempts"]),
            "shell rectangle status does not match the recorded HRESULT")


def validate_pass(data):
    require(set(data) == {"result", "cases", "scope", "startup_proofs"} and
            data["result"] == "PASS" and data["cases"] == NATIVE_CASES + PRODUCT_CASES and
            data["scope"] == SCOPE, "External clipboard proof missing or incomplete")
    proofs = data["startup_proofs"]
    require(isinstance(proofs, list) and len(proofs) == len(PRODUCT_CASES),
            "packaged startup proofs missing")
    nonces = set()
    for label, proof in zip(PRODUCT_CASES, proofs):
        marker = proof.get("startup")
        require(proof.get("case") == label and startup_ready(marker) and
                proof.get("startup_stages") == STARTUP_STAGES and
                type(proof.get("pid")) is int and proof["pid"] > 0 and
                marker.get("pid") == proof["pid"] and
                marker.get("nonce") == proof.get("nonce") and
                isinstance(proof.get("nonce"), str) and
                re.fullmatch(r"[0-9a-f]{32}", proof["nonce"]) and
                proof["nonce"] not in nonces and proof.get("bare_v_dispatched") is True,
                "packaged startup or actual hotkey dispatch proof incomplete")
        nonces.add(proof["nonce"])
        # A shell geometry result is deliberately not a startup/clipboard
        # criterion. Do not equate its absence with icon creation or visibility.
        validate_shell_rect(proof.get("shell_icon_rect", {}))
    return True


def require(condition, message):
    if not condition:
        raise RuntimeError(message)


class Unavailable(Exception):
    pass


def sig(lib, name, result, *args):
    func = getattr(lib, name)
    func.restype, func.argtypes = result, list(args)
    return func


def winapi():
    u, k = C.WinDLL("user32", use_last_error=True), C.WinDLL("kernel32", use_last_error=True)
    p, i, d, b, s = C.c_void_p, C.c_int, W.DWORD, W.BOOL, W.LPCWSTR
    ns = SimpleNamespace()
    for name, result, args in [
        ("CreateWindowExW", p, (d, s, s, d, i, i, i, i, p, p, p, p)), ("SetFocus", p, (p,)),
        ("ShowWindow", b, (p, i)), ("SetForegroundWindow", b, (p,)), ("GetForegroundWindow", p, ()),
        ("GetFocus", p, ()), ("SendMessageW", C.c_ssize_t, (p, W.UINT, C.c_size_t, C.c_ssize_t)),
        ("GetWindowThreadProcessId", d, (p, C.POINTER(d))),
        ("IsWindowVisible", b, (p,)), ("EnumWindows", b, (p, C.c_ssize_t)),
        ("FindWindowW", p, (s, s)),
        ("SetWindowLongPtrW", C.c_ssize_t, (p, i, C.c_ssize_t)),
        ("CallWindowProcW", C.c_ssize_t, (p, p, W.UINT, C.c_size_t, C.c_ssize_t)),
        ("IsClipboardFormatAvailable", b, (W.UINT,)), ("SetWindowTextW", b, (p, s)), ("GetWindowTextW", i, (p, W.LPWSTR, i)),
        ("PeekMessageW", b, (C.POINTER(W.MSG), p, d, d, d)), ("TranslateMessage", b, (C.POINTER(W.MSG),)),
        ("DispatchMessageW", C.c_ssize_t, (C.POINTER(W.MSG),)), ("DestroyWindow", b, (p,)),
        ("OpenClipboard", b, (p,)), ("EmptyClipboard", b, ()), ("SetClipboardData", p, (W.UINT, p)),
        ("CloseClipboard", b, ()), ("GetClipboardSequenceNumber", d, ()), ("GetAsyncKeyState", C.c_short, (i,)),
        ("SendInput", W.UINT, (W.UINT, p, i)), ("AllowSetForegroundWindow", b, (d,)),
    ]:
        setattr(ns, name, sig(u, name, result, *args))
    for name, result, args in [
        ("GlobalAlloc", p, (W.UINT, C.c_size_t)), ("GlobalLock", p, (p,)),
        ("GlobalUnlock", b, (p,)), ("GlobalFree", p, (p,)),
    ]:
        setattr(ns, name, sig(k, name, result, *args))
    return ns


def publish_text(w):
    # Caller already owns the clipboard, or Windows is delivering WM_RENDERFORMAT.
    raw = (TEXT + "\0").encode("utf-16-le")
    h = w.GlobalAlloc(2, len(raw))
    require(h, "GlobalAlloc failed")
    try:
        dest = w.GlobalLock(h)
        require(dest, "GlobalLock failed")
        try:
            C.memmove(dest, raw, len(raw))
        finally:
            w.GlobalUnlock(h)
        require(w.SetClipboardData(13, h), "could not publish CF_UNICODETEXT")
        h = None
    finally:
        if h:
            w.GlobalFree(h)


def seed_clipboard(w, hwnd, delayed=False):
    require(w.OpenClipboard(hwnd), "test peer could not open the disposable clipboard")
    try:
        require(w.EmptyClipboard(), "could not empty synthetic clipboard")
        if delayed:
            # NULL is the documented delayed-rendering registration; the successful
            # call also returns NULL. Check the actual advertised format afterwards.
            w.SetClipboardData(13, None)
        else:
            publish_text(w)
    finally:
        w.CloseClipboard()
    require(w.IsClipboardFormatAvailable(13), "synthetic CF_UNICODETEXT missing")


def peer(pipe):
    # This process has no Prisc DLL. It owns a real EDIT control and its *own* Windows message queue.
    w, top = winapi(), None
    try:
        top = w.CreateWindowExW(0, "STATIC", "Prisc disposable clipboard receiver", 0x00CF0000,
                                100, 100, 480, 160, None, None, None, None)
        require(top, "test top-level creation failed")
        edit = w.CreateWindowExW(0, "EDIT", "", 0x50000080, 10, 10, 420, 50, top, None, None, None)
        require(edit, "native EDIT creation failed")
        render_requests = 0
        render_error = None

        @C.WINFUNCTYPE(C.c_ssize_t, C.c_void_p, W.UINT, C.c_size_t, C.c_ssize_t)
        def owner_proc(hwnd, message, wp, lp):
            nonlocal render_requests, render_error
            if message == 0x0305:  # WM_RENDERFORMAT; do not call OpenClipboard
                render_requests += 1
                try:
                    require(wp == 13, "unexpected delayed clipboard format")
                    publish_text(w)
                except Exception as exc:
                    render_error = str(exc)
                return 0
            return w.CallWindowProcW(old_proc, hwnd, message, wp, lp)

        old_proc = w.SetWindowLongPtrW(top, -4, C.cast(owner_proc, C.c_void_p).value)
        require(old_proc, "could not install delayed text owner")
        w.ShowWindow(top, 5)
        pipe.send(("ready", top))
        msg = W.MSG()
        while True:
            while w.PeekMessageW(C.byref(msg), None, 0, 0, 1):
                w.TranslateMessage(C.byref(msg))
                w.DispatchMessageW(C.byref(msg))
            if not pipe.poll(.005):
                continue
            command = pipe.recv()
            if command == "exit":
                break
            if command == "focus":
                w.SetForegroundWindow(top)
                w.SetFocus(edit)
            elif command in ("reset", "delayed"):
                require(w.SetWindowTextW(edit, ""), "EDIT reset failed")
                render_requests = 0
                seed_clipboard(w, top, delayed=command == "delayed")
            elif command == "fill":
                require(w.SetWindowTextW(edit, TEXT), "EDIT fill failed")
                w.SendMessageW(edit, 0x00B1, 0, -1)  # EM_SETSEL; no clipboard command
            elif command == "clear":
                require(w.SetWindowTextW(edit, ""), "EDIT clear failed")
            elif command != "state":
                raise ValueError(command)
            buf = C.create_unicode_buffer(256)
            w.GetWindowTextW(edit, buf, len(buf))
            require(render_error is None, f"delayed clipboard renderer failed: {render_error}")
            pipe.send(("state", w.GetForegroundWindow() == top and w.GetFocus() == edit,
                       buf.value, w.GetClipboardSequenceNumber(), render_requests))
    except Exception as exc:
        pipe.send(("error", str(exc)))
    finally:
        if top:
            w.DestroyWindow(top)
        pipe.close()


class RustString(C.Structure):
    _fields_ = [("ptr", C.c_void_p), ("len", C.c_size_t)]


class Event(C.Structure):
    _fields_ = [(name, C.c_uint32) for name in
                ("kind", "id", "key", "mods", "raw_code", "ch", "flags", "hook_state")] + [("reason", RustString)]


def native(path):
    dll = C.CDLL(str(path.resolve(strict=True)))
    h, u, i = C.c_void_p, C.c_uint32, C.c_int32
    return SimpleNamespace(
        create=sig(dll, "prisc_hotkeys_create", i, C.POINTER(h)),
        register=sig(dll, "prisc_hotkeys_register", i, h, i, u, C.POINTER(u), C.POINTER(i)),
        record=sig(dll, "prisc_hotkeys_start_recording", i, h, C.POINTER(u)),
        next=sig(dll, "prisc_hotkeys_next_event", i, h, u, C.POINTER(Event)),
        destroy=sig(dll, "prisc_hotkeys_destroy", i, h),
        free=sig(dll, "prisc_string_free", i, C.POINTER(RustString)),
    )


def event(api, hook, timeout):
    e = Event()
    status = api.next(hook, timeout, C.byref(e))
    if status == 2:
        return None
    require(status == 0, f"next_event returned {status}")
    if e.reason.ptr:
        reason = C.string_at(e.reason.ptr, e.reason.len).decode("utf-8", "replace")
        api.free(C.byref(e.reason))
        raise RuntimeError(f"hook reported {reason}")
    return (e.kind, e.id, e.key, e.mods, e.hook_state)


def send(w, edges):
    class Key(C.Structure):
        _fields_ = [("vk", W.WORD), ("scan", W.WORD), ("flags", W.DWORD), ("time", W.DWORD), ("extra", C.c_size_t)]
    class Mouse(C.Structure):
        _fields_ = [("dx", W.LONG), ("dy", W.LONG), ("data", W.DWORD), ("flags", W.DWORD),
                    ("time", W.DWORD), ("extra", C.c_size_t)]
    class Payload(C.Union):
        _fields_ = [("key", Key), ("mouse", Mouse)]
    class Input(C.Structure):
        _fields_ = [("kind", W.DWORD), ("payload", Payload)]
    batch = (Input * len(edges))()
    for item, (vk, up) in zip(batch, edges):
        item.kind = 1
        item.payload.key = Key(vk, {CTRL: 0x1D, V: 0x2F, C_KEY: 0x2E, X: 0x2D}[vk], 2 if up else 0, 0, 0)
    require(w.SendInput(len(batch), batch, C.sizeof(Input)) == len(batch), "SendInput did not deliver the requested batch")


def pressed_as(w, vk, desired):
    deadline = time.monotonic() + 1
    while bool(w.GetAsyncKeyState(vk) & 0x8000) != desired:
        if time.monotonic() >= deadline:
            return False
        time.sleep(.005)
    return True


def check(path):
    w, api = winapi(), native(path)
    conn, child_conn = mp.Pipe()
    child = mp.Process(target=peer, args=(child_conn,))
    child.start()
    child_conn.close()

    def reply():
        require(conn.poll(8), "peer timed out")
        response = conn.recv()
        require(response[0] != "error", f"peer failed: {response}")
        return response

    def state(command="state"):
        conn.send(command)
        r = reply()
        require(r[0] == "state", f"unexpected peer response: {r[0]}")
        return r[1:4]  # foreground + caret, EDIT contents, sequence

    try:
        ready, top = reply()
        require(ready == "ready", "missing synthetic EDIT peer")
        w.AllowSetForegroundWindow(child.pid)
        if not any(state("focus")[0] for _ in range(5)):
            raise Unavailable("disposable runner has no foreground desktop for the independent Win32 EDIT")
        if any(w.GetAsyncKeyState(vk) & 0x8000 for vk in (CTRL, 0xA3, 0x10, 0x12, 0x5B, 0x5C, V)):
            raise Unavailable("another key was already held before the synthetic test")
        cases = []
        for label in NATIVE_CASES:
            def foreground():
                require(w.GetForegroundWindow() == top and state()[0], "focus lost during the test")

            foreground()
            active, text, seq = state("reset")
            require(active and text == "" and seq, "synthetic input failed to initialize")
            hook = C.c_void_p()
            registered, session = C.c_uint32(), C.c_uint32()
            preheld = label.startswith("preheld")
            assignment = label.endswith("assignment")
            ctrl_down = False
            try:
                if preheld:
                    foreground()
                    ctrl_down = True
                    send(w, [(CTRL, False)])
                    require(pressed_as(w, CTRL, True), "Ctrl was not down before hook creation")
                if label != "no-hook control":
                    require(api.create(C.byref(hook)) == 0 and hook.value, "could not start native hook")
                    require(event(api, hook, 3000) == (5, 0, 0, 0, 0), "initial hook state is not Running")
                    refusal = C.c_int32()
                    require(api.register(hook, KEY_V, 0, C.byref(registered), C.byref(refusal)) == 0 and registered.value,
                            "could not arm plain V, a competing binding")
                    if assignment:
                        require(api.record(hook, C.byref(session)) == 0 and session.value, "shortcut assignment failed")
                time.sleep(.15)
                require(state() == (True, "", seq), "idle/initialization changed text, clipboard or focus")
                foreground()
                ctrl_down = True
                edges = ([] if preheld else [(CTRL, False)]) + [(V, False), (V, True), (CTRL, True)]
                send(w, edges)
                require(pressed_as(w, CTRL, False), "Ctrl did not release")
                ctrl_down = False
                end = time.monotonic() + 2
                while time.monotonic() < end and state()[1] != TEXT:
                    time.sleep(.015)
                require(state() == (True, TEXT, seq),
                        f"{label}: external EDIT paste mismatch, clipboard write or focus change")
                if hook.value:
                    events = []
                    while (e := event(api, hook, 100)) is not None:
                        events.append(e)
                    expected = [(3, session.value, KEY_V, CONTROL, 0)] if assignment else []
                    require(events == expected, f"unexpected native actions on Ctrl+V: {events}")
                    # Verify an active hook actually sees an ordinary input on this desktop.
                    foreground()
                    send(w, [(V, False), (V, True)])
                    e = event(api, hook, 2000)
                    require(e is not None and e[:2] == (1, registered.value), "bare-V positive control did not fire")
                    require(state() == (True, TEXT, seq), "bare-V positive control was not swallowed")
                cases.append(label)
            finally:
                if ctrl_down:
                    send(w, [(CTRL, True)])
                if hook.value:
                    require(api.destroy(hook) == 0, "hook destroy failed")
        return cases
    finally:
        try:
            if child.is_alive():
                conn.send("exit")
            child.join(3)
            if child.is_alive():
                child.terminate()
                child.join(3)
        finally:
            conn.close()


def process_windows(w, process_id, visible_only=False):
    windows = []

    @C.WINFUNCTYPE(W.BOOL, C.c_void_p, C.c_ssize_t)
    def visit(hwnd, _):
        pid = W.DWORD()
        w.GetWindowThreadProcessId(hwnd, C.byref(pid))
        if pid.value == process_id and (not visible_only or w.IsWindowVisible(hwnd)):
            windows.append(hwnd)
        return True

    require(w.EnumWindows(visit, 0), "could not enumerate packaged app windows")
    return windows


def visible_windows(w, process_id):
    return process_windows(w, process_id, visible_only=True)


def shell_icon_rect(w, process_id):
    # Avalonia.Win32 12.2.1 TrayIconImpl registers its first icon with
    # hWnd = Win32Platform.Instance.Handle, uID = ++s_nextUniqueId (1).
    # The shell API reports a rectangle, not general process readiness.
    # Avalonia's NIM_ADD result is not exposed and may fail, and the shell
    # need not expose icon geometry. Record it separately; never infer a
    # visible/registered tray icon if this API cannot supply a rectangle.
    class NotifyIconIdentifier(C.Structure):
        _fields_ = [("cbSize", W.DWORD), ("hWnd", C.c_void_p),
                    ("uID", W.UINT), ("guidItem", C.c_ubyte * 16)]

    shell = C.WinDLL("shell32", use_last_error=True)
    get_rect = sig(shell, "Shell_NotifyIconGetRect", C.c_long,
                   C.POINTER(NotifyIconIdentifier), C.POINTER(W.RECT))
    observation = {"status": "not_proven", "taskbar_window_present": bool(w.FindWindowW("Shell_TrayWnd", None)),
                   "attempts": []}
    for hwnd in process_windows(w, process_id):
        icon = NotifyIconIdentifier()
        icon.cbSize = C.sizeof(icon)
        icon.hWnd = hwnd
        icon.uID = 1
        rect = W.RECT()
        hr = int(get_rect(C.byref(icon), C.byref(rect)))
        observation["attempts"].append({"hwnd": hex(hwnd), "hresult": hr})
        if hr == 0:  # S_OK
            observation["status"] = "rect_available"
            break
    return observation


def observe_shell(w, pid):
    try:
        return shell_icon_rect(w, pid)
    except Exception as exc:
        # Diagnostic failure cannot replace the independent startup proof or
        # change the six real clipboard/hotkey acceptance cases.
        return {"status": "not_proven", "error": str(exc)}


def check_product(package, completed, proofs):
    # Private disposable runner settings only; never modify a personal profile.
    path = package / "Prisc.Ui.exe"
    require(path.is_file(), "packaged Prisc.Ui.exe missing")
    settings = Path(os.environ["APPDATA"]) / "PriscRu" / "PriscRu.Settings.json"
    log_path = Path(os.environ["LOCALAPPDATA"]) / "PriscRu" / "logs" / "PriscRu.log"
    backup = settings.read_bytes() if settings.exists() else None
    settings.parent.mkdir(parents=True, exist_ok=True)
    config = {
        "Capture": {"KeepCapturerWarm": False},
        "Editor": {"RestoreSessionsOnPriscStart": False},
        "Uploads": {"Mode": "Off"},
        # V/C/X deliberately compete with ordinary editor input if a Ctrl
        # edge is lost. No global clipboard actions or real files/accounts.
        "Hotkeys": {"DefaultsVersion": 1, "ShowRecentShortcut": "V",
                    "ColorWheelShortcut": "C", "NewImageEditorShortcut": "X"}
    }
    w = winapi()
    conn, child_conn = mp.Pipe()
    child = mp.Process(target=peer, args=(child_conn,))
    child.start()
    child_conn.close()

    def reply():
        require(conn.poll(8), "product peer timed out")
        result = conn.recv()
        require(result[0] != "error", f"product peer failed: {result}")
        return result

    def state(command="state"):
        conn.send(command)
        r = reply()
        require(r[0] == "state", f"unexpected product peer response: {r[0]}")
        return r[1:]

    def wait_for(predicate, message, seconds=4):
        deadline = time.monotonic() + seconds
        while time.monotonic() < deadline:
            if predicate():
                return
            time.sleep(.025)
        require(predicate(), message)

    def alive_in_background():
        require(process.poll() is None, "packaged tray app exited unexpectedly")
        require(not visible_windows(w, process.pid), "packaged tray app unexpectedly opened a window")
        require(w.GetForegroundWindow() == top and state()[0],
                "packaged tray app changed foreground/focus")

    def chord(key, preheld=False):
        alive_in_background()
        send(w, ([] if preheld else [(CTRL, False)]) +
             [(key, False), (key, True), (CTRL, True)])
        require(pressed_as(w, CTRL, False), "Ctrl did not release in product case")

    def pasted(expected_seq):
        wait_for(lambda: state()[1] == TEXT, "packaged tray app interfered with external paste")
        require(state() == (True, TEXT, expected_seq, 0),
                "packaged tray app changed clipboard, rendered stale text, or took focus")

    def exercise(preheld, nonce):
        # Seed an advertised but unrendered value before launch. A read of
        # CF_UNICODETEXT triggers WM_RENDERFORMAT in the independent owner.
        # A write changes the sequence; idle background must do neither.
        active, edit, seq, reads = state("delayed")
        require(active and edit == "" and reads == 0, "delayed clipboard initialization failed")
        if preheld:
            send(w, [(CTRL, False)])
            require(pressed_as(w, CTRL, True), "Ctrl not held before packaged app startup")
        process = subprocess.Popen([str(path), "--autostarted"], cwd=package,
                                   env=dict(os.environ, PRISC_DISABLE_TELEMETRY="1",
                                            PRISC_CLIPBOARD_ACCEPTANCE_NONCE=nonce))
        return process, seq

    process = None
    try:
        ready, top = reply()
        require(ready == "ready", "missing independent product peer")
        w.AllowSetForegroundWindow(child.pid)
        require(any(state("focus")[0] for _ in range(5)), "foreground was available for native test but lost before product test")
        # Prove the delayed-read detector itself on the same real EDIT,
        # without Prisc: a real paste must trigger exactly one render.
        require(state("delayed")[3] == 0, "delayed control could not initialize")
        send(w, [(CTRL, False), (V, False), (V, True), (CTRL, True)])
        wait_for(lambda: state()[1] == TEXT, "delayed control paste failed")
        require(state()[3] == 1, "delayed clipboard read detector did not observe the control paste")
        settings.write_text(json.dumps(config), encoding="utf-8")
        for label in PRODUCT_CASES:
            preheld = "preheld" in label
            proof = {"case": label, "nonce": uuid.uuid4().hex, "startup": None,
                     "bare_v_dispatched": False}
            proofs.append(proof)
            try:
                process, idle_sequence = exercise(preheld, proof["nonce"])
                proof["pid"] = process.pid
                def idle_untouched():
                    alive_in_background()
                    require(state() == (True, "", idle_sequence, 0),
                            "packaged tray app requested delayed text or changed clipboard while idle")
                    if preheld:
                        require(bool(w.GetAsyncKeyState(CTRL) & 0x8000),
                                "Ctrl was released during packaged startup/idle")

                # A fixed delay, loaded DLL, or generic process/pipe presence
                # cannot prove startup. Require the exact PID/nonce stamp from
                # completed real App startup, tray attachment and the actual
                # registered ordinary V/C/X hotkeys. Preserve external focus,
                # delayed-text ownership and preheld Ctrl during the whole wait.
                def ready():
                    idle_untouched()
                    try:
                        log = log_path.read_text(encoding="utf-8", errors="replace")
                    except (FileNotFoundError, PermissionError):
                        return False
                    proof["startup_stages"] = startup_stages(log, proof["nonce"], process.pid)
                    marker = startup_marker(log, proof["nonce"], process.pid)
                    proof["startup"] = marker
                    if marker is not None:
                        require(startup_ready(marker),
                                "packaged startup marker reports disabled/unregistered action or non-tray launch")
                        require(proof["startup_stages"] == STARTUP_STAGES,
                                "packaged startup steps missing or out of order")
                        return True
                    return False

                try:
                    wait_for(ready, "packaged app startup/hotkey readiness was not proven", 45)
                finally:
                    proof["shell_icon_rect"] = observe_shell(w, process.pid)
                end = time.monotonic() + 8
                while time.monotonic() < end:
                    idle_untouched()
                    time.sleep(.075)
                # Delayed rendering itself may increment sequence; use eager
                # synthetic data for exact unchanged-sequence paste assertions.
                active, edit, seq, reads = state("reset")
                require(active and edit == "" and reads == 0, "eager clipboard initialization failed")
                if preheld:
                    require(pressed_as(w, CTRL, True), "Ctrl was released before the first product paste")
                chord(V, preheld)
                pasted(seq)
                for key in (C_KEY, X):
                    # Genuine native EDIT Copy/Cut, selected via EM_SETSEL.
                    # Reset advertises delayed TEXT from the owner;
                    # copy/cut must replace that delayed owner rather than consume it.
                    active, edit, original_seq, reads = state("delayed")
                    require(active and edit == "" and reads == 0, "could not prepare copy/cut")
                    require(state("fill")[:2] == (True, TEXT), "could not select source text")
                    chord(key)
                    wait_for(lambda: state()[2] != original_seq, "external copy/cut failed to publish clipboard data")
                    active, edit, after_seq, reads = state()
                    require(active and reads == 0 and edit == (TEXT if key == C_KEY else ""),
                            "external copy/cut selected text or delayed owner was changed incorrectly")
                    require(state("clear") == (True, "", after_seq, 0), "copy/cut roundtrip reset failed")
                    chord(V)
                    pasted(after_seq)
                # Product-positive control: the very same bare V binding
                # should activate the real, previously background instance.
                # This confirms real hotkey dispatch, rather than an unloaded
                # hook or a dummy exe. No specific Telegram claim follows.
                alive_in_background()
                w.AllowSetForegroundWindow(process.pid)
                send(w, [(V, False), (V, True)])

                wait_for(lambda: bool(visible_windows(w, process.pid)),
                         "packaged app bare-V Show Recent positive control did not activate", 10)
                require(process.poll() is None and state()[1:] == (TEXT, after_seq, 0),
                        "packaged app positive control failed or bare V reached the EDIT")
                proof["bare_v_dispatched"] = True
                completed.append(label)
            finally:
                # A failure before chord() must not leave the synthetic Ctrl down.
                if w.GetAsyncKeyState(CTRL) & 0x8000:
                    send(w, [(CTRL, True)])
                if process is not None:
                    if process.poll() is None:
                        process.terminate()
                    process.wait(timeout=10)
                    process = None
            if label != PRODUCT_CASES[-1]:
                w.AllowSetForegroundWindow(child.pid)
                require(any(state("focus")[0] for _ in range(5)), "could not refocus independent EDIT before next product case")
    finally:
        try:
            if child.is_alive():
                conn.send("exit")
            child.join(3)
            if child.is_alive():
                child.terminate()
                child.join(3)
        finally:
            conn.close()
            if backup is not None:
                settings.write_bytes(backup)
            elif settings.exists():
                settings.unlink()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--package", type=Path, required=True)
    parser.add_argument("--disposable-runner", action="store_true")
    args = parser.parse_args()
    completed, proofs = [], []
    try:
        if sys.platform != "win32" or C.sizeof(C.c_void_p) != 8:
            raise Unavailable("requires Windows x64")
        if not (args.disposable_runner and os.getenv("GITHUB_ACTIONS") == "true"
                and os.getenv("RUNNER_ENVIRONMENT") == "github-hosted"):
            raise Unavailable("refusing to synthesize input or replace clipboard outside an explicitly disposable GitHub-hosted runner")
        package = args.package.resolve(strict=True)
        completed.extend(check(package / "prisc_interop.dll"))
        check_product(package, completed, proofs)
        result = {"result": "PASS", "cases": completed, "scope": SCOPE,
                  "startup_proofs": proofs}
        validate_pass(result)
    except Unavailable as e:
        print(json.dumps({"result": "SKIP", "reason": str(e)}))
        return 77
    except Exception as e:
        print(json.dumps({"result": "FAIL", "reason": str(e), "completed_cases": completed,
                          "startup_proofs": proofs}))
        return 1
    print(json.dumps(result))
    return 0


if __name__ == "__main__":
    sys.exit(main())
