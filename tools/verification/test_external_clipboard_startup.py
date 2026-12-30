"""Pure fixture/gate regression tests; never access a system clipboard or start Prisc."""
import unittest
from external_clipboard_smoke import (
    NATIVE_CASES, PRODUCT_CASES, SCOPE, STARTUP_FLAGS, STARTUP_PREFIX, STAGE_PREFIX,
    STARTUP_STAGES, startup_marker, startup_ready, startup_stages, validate_pass,
)

A = "1" * 32
B = "2" * 32


def line(nonce=A, pid=42, flags=None):
    if flags is None:
        flags = {n: 1 for n in STARTUP_FLAGS}
    return ("2026-01-01 10:11:12.123 " + STARTUP_PREFIX + f" nonce={nonce} pid={pid} " +
            " ".join(f"{n}={flags[n]}" for n in STARTUP_FLAGS) + "\n")


def stages(nonce=A, pid=42):
    return "".join(f"{STAGE_PREFIX} nonce={nonce} pid={pid} stage={stage}\n"
                   for stage in STARTUP_STAGES)


def passing():
    return {
        "result": "PASS", "cases": NATIVE_CASES + PRODUCT_CASES, "scope": SCOPE,
        "startup_proofs": [{"case": label, "nonce": n, "pid": pid,
            "startup": startup_marker(line(n, pid), n, pid),
            "startup_stages": STARTUP_STAGES[:], "bare_v_dispatched": True,
            "shell_icon_rect": {"status": "not_proven", "taskbar_window_present": False, "attempts": []}}
            for label, n, pid in zip(PRODUCT_CASES, (A, B), (42, 43))]
    }


class StartupTests(unittest.TestCase):
    def test_exact_complete_marker(self):
        self.assertTrue(startup_ready(startup_marker(line(), A, 42)))
        self.assertEqual(startup_stages(stages(), A, 42), STARTUP_STAGES)
        self.assertEqual(startup_stages(stages() + line(), A, 42), STARTUP_STAGES)
        # Later stage messages cannot turn a prematurely emitted final marker into a proof.
        self.assertEqual(startup_stages(line() + stages(), A, 42), [])

    def test_stale_nonce_and_partial_log_line_never_grant(self):
        self.assertIsNone(startup_marker(line(B), A, 42))
        self.assertIsNone(startup_marker(line()[:-1], A, 42))
        self.assertEqual(startup_stages(stages(B), A, 42), [])

    def test_wrong_pid_malformed_duplicate_are_rejected(self):
        for log in (line(pid=43), line().replace("tray=1", "tray=bogus"), line() * 2):
            with self.subTest(log=log), self.assertRaises(RuntimeError):
                startup_marker(log, A, 42)
        with self.assertRaises(RuntimeError):
            startup_stages(stages(pid=43), A, 42)

    def test_no_readiness_for_any_false_flag(self):
        for name in STARTUP_FLAGS:
            with self.subTest(name=name):
                f = {n: int(n != name) for n in STARTUP_FLAGS}
                self.assertFalse(startup_ready(startup_marker(line(flags=f), A, 42)))

    def test_missing_shell_rectangle_does_not_weaken_real_readiness_or_dispatch(self):
        self.assertTrue(validate_pass(passing()))
        good = passing()
        good["startup_proofs"][0]["shell_icon_rect"] = {
            "status": "rect_available", "taskbar_window_present": True,
            "attempts": [{"hwnd": "0x1", "hresult": 0}]}
        self.assertTrue(validate_pass(good))

    def test_pass_requires_all_six_cases_and_both_real_process_proofs(self):
        bad = []
        p = passing(); p["cases"].pop(); bad.append(p)
        p = passing(); p["startup_proofs"].pop(); bad.append(p)
        p = passing(); p["startup_proofs"][0]["startup"] = None; bad.append(p)
        for flag in STARTUP_FLAGS:
            p = passing(); p["startup_proofs"][0]["startup"][flag] = False; bad.append(p)
        p = passing(); p["startup_proofs"][0]["bare_v_dispatched"] = False; bad.append(p)
        p = passing(); p["startup_proofs"][0]["pid"] = 999; bad.append(p)
        p = passing(); p["startup_proofs"][0]["startup_stages"].pop(); bad.append(p)
        p = passing(); p["startup_proofs"][1]["nonce"] = A; p["startup_proofs"][1]["startup"]["nonce"] = A; bad.append(p)
        p = passing(); p["startup_proofs"][0]["shell_icon_rect"] = {"status": "rect_available", "attempts": []}; bad.append(p)
        p = passing(); del p["startup_proofs"][0]["shell_icon_rect"]; bad.append(p)
        for rect in (
            {"status": "not_proven"},
            {"status":"not_proven", "taskbar_window_present": True, "attempts":[{"hwnd":"0x1", "hresult":0}]},
            {"status":"rect_available", "taskbar_window_present": True, "attempts":[{"hwnd":"0x1", "hresult":False}]},
            {"status":"not_proven", "taskbar_window_present": True, "attempts":[{"hwnd":"fake", "hresult":-1}]},
            {"status":"not_proven", "error":""},
            {"status":"rect_available", "error":"failed"},
        ):
            p = passing(); p["startup_proofs"][0]["shell_icon_rect"] = rect; bad.append(p)
        for i, p in enumerate(bad):
            with self.subTest(case=i), self.assertRaises(RuntimeError):
                validate_pass(p)


if __name__ == "__main__":
    unittest.main()
