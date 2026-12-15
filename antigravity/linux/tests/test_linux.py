# Copyright (C) 2026 wynneceles
# This program is free software under the GNU General Public License v3.

from __future__ import annotations

import json
import os
import shlex
import shutil
import socket
import subprocess
import sys
import tempfile
import threading
import types
import unittest
from pathlib import Path
from unittest import mock

SRC_DIR = Path(__file__).resolve().parent.parent / "src"
sys.path.insert(0, str(SRC_DIR))

import cairo  # noqa: E402
from config import Config  # noqa: E402
from icon import render_sni_pixmaps, write_png  # noqa: E402
from media import ResolvedMedia, find_ffmpeg  # noqa: E402
from player import Phase, Show, _set_surface_input_region  # noqa: E402
from subtitles import compute_font_size, render_subtitle_to_png  # noqa: E402
from tray import TrayIcon  # noqa: E402
from window_tracker import (  # noqa: E402
    BaseTracker,
    FallbackTracker,
    GnomeWaylandTracker,
    HyprlandTracker,
    KWinWaylandTracker,
    ProcessWatcher,
    TargetWindow,
    X11Tracker,
    find_antigravity_pids,
    is_antigravity_main_process,
)


class ConfigTests(unittest.TestCase):
    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory()
        self._old_cfg = os.environ.get("XDG_CONFIG_HOME")
        os.environ["XDG_CONFIG_HOME"] = self._tmp.name

    def tearDown(self) -> None:
        if self._old_cfg is None:
            os.environ.pop("XDG_CONFIG_HOME", None)
        else:
            os.environ["XDG_CONFIG_HOME"] = self._old_cfg
        self._tmp.cleanup()

    def test_defaults_and_roundtrip(self) -> None:
        cfg = Config.load()
        self.assertTrue(cfg.play_intro)
        self.assertTrue(cfg.loop_background)
        self.assertAlmostEqual(cfg.fade_start_seconds, 12.93)
        self.assertAlmostEqual(cfg.fade_duration_seconds, 1.2)
        self.assertAlmostEqual(cfg.residual_alpha, 0.25)
        self.assertAlmostEqual(cfg.intro_volume, 1.0)
        self.assertFalse(cfg.show_subtitles)
        self.assertEqual(len(cfg.subtitles), 2)
        self.assertTrue(Config.file_path().is_file())

    def test_legacy_enabled_and_clamping(self) -> None:
        p = Config.file_path()
        p.parent.mkdir(parents=True, exist_ok=True)
        p.write_text(
            json.dumps({"enabled": False, "residualAlpha": 4.2, "introVolume": -0.5}),
            encoding="utf-8",
        )
        cfg = Config.load()
        self.assertFalse(cfg.play_intro)
        self.assertAlmostEqual(cfg.residual_alpha, 1.0)
        self.assertAlmostEqual(cfg.intro_volume, 0.0)


class IconTests(unittest.TestCase):
    def test_sni_argb_big_endian(self) -> None:
        pixmaps = render_sni_pixmaps((22, 32, 48))
        self.assertEqual([w for w, _h, _b in pixmaps], [22, 32, 48])
        w, h, data = pixmaps[1]
        self.assertEqual(len(data), w * h * 4)
        # Top-left corner (0,0) should be transparent
        self.assertEqual(data[0], 0)
        # Center (16,16) should be opaque ARGB with blue/purple components
        off = (16 * w + 16) * 4
        a, r, g, b = data[off], data[off + 1], data[off + 2], data[off + 3]
        self.assertEqual(a, 255)
        self.assertGreater(b, 150)
        self.assertGreater(r, 80)
        self.assertGreater(g, 100)

    def test_write_png(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            out = Path(tmp) / "icon.png"
            write_png(out, 128)
            raw = out.read_bytes()
            self.assertTrue(raw.startswith(b"\x89PNG"))


class SubtitleTests(unittest.TestCase):
    def test_font_size_formula(self) -> None:
        self.assertAlmostEqual(compute_font_size(1550, 1000, 0.6), 60.0)
        self.assertAlmostEqual(compute_font_size(300, 200, 0.6), 18.0)

    def test_render_subtitle_to_png(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            bg = Path(tmp) / "bg.png"
            out = Path(tmp) / "out.png"
            surf = cairo.ImageSurface(cairo.FORMAT_ARGB32, 1280, 720)
            ctx = cairo.Context(surf)
            ctx.set_source_rgb(0.1, 0.12, 0.2)
            ctx.paint()
            surf.write_to_png(str(bg))

            render_subtitle_to_png(bg, out, "Where twin stars align, my blades carve a new horizon.")
            self.assertTrue(out.is_file())

            s_bg = cairo.ImageSurface.create_from_png(str(bg))
            s_out = cairo.ImageSurface.create_from_png(str(out))
            d_bg = bytes(s_bg.get_data())
            d_out = bytes(s_out.get_data())
            self.assertNotEqual(d_bg, d_out)

            # Bottom subtitle band around 85% height must differ, top band must remain unchanged
            stride = s_out.get_stride()
            top_slice = slice(0, 100 * stride)
            bot_slice = slice(int(0.78 * 720) * stride, int(0.92 * 720) * stride)
            self.assertEqual(d_bg[top_slice], d_out[top_slice])
            self.assertNotEqual(d_bg[bot_slice], d_out[bot_slice])


class ProcessTests(unittest.TestCase):
    def test_excludes_self_and_shell(self) -> None:
        self.assertFalse(is_antigravity_main_process(os.getpid()))
        self.assertFalse(is_antigravity_main_process(1))
        pids = find_antigravity_pids()
        # Any returned pid must have executable or comm named antigravity and no --type=
        for pid in pids:
            cmd = Path(f"/proc/{pid}/cmdline").read_bytes().replace(b"\x00", b" ").decode("utf-8", "replace")
            self.assertNotIn("--type=", cmd)
            self.assertNotIn("--import=", cmd)
        watcher = ProcessWatcher(ignore_existing=True)
        launched, exited = watcher.poll()
        self.assertEqual(launched, [])
        self.assertFalse(exited)


class ShellScriptTests(unittest.TestCase):
    def test_bash_syntax(self) -> None:
        linux_dir = Path(__file__).resolve().parent.parent
        for name in ("antigravity-boot-animation", "install.sh", "uninstall.sh", "web-install.sh"):
            script = linux_dir / name
            res = subprocess.run(["bash", "-n", str(script)], capture_output=True, text=True)
            self.assertEqual(res.returncode, 0, f"{name}: {res.stderr}")
        if shutil.which("dash"):
            res = subprocess.run(
                ["dash", "-n", str(linux_dir / "antigravity-boot-animation")],
                capture_output=True,
                text=True,
            )
            self.assertEqual(res.returncode, 0, f"dash: {res.stderr}")
        if shutil.which("node"):
            res_kwin = subprocess.run(
                ["node", "--check", str(linux_dir / "kwin-script" / "tracker.js")],
                capture_output=True,
                text=True,
            )
            self.assertEqual(res_kwin.returncode, 0, res_kwin.stderr)
            ext_path = linux_dir / "gnome-extension" / "antigravity-boot-animation@wynneceles.github.io" / "extension.js"
            res_ext = subprocess.run(
                ["node", "--check", "--input-type=module"],
                input=ext_path.read_text(encoding="utf-8"),
                capture_output=True,
                text=True,
            )
            self.assertEqual(res_ext.returncode, 0, res_ext.stderr)

    def test_extension_js_security_and_compat_invariants(self) -> None:
        linux_dir = Path(__file__).resolve().parent.parent
        ext_js = (
            linux_dir
            / "gnome-extension"
            / "antigravity-boot-animation@wynneceles.github.io"
            / "extension.js"
        ).read_text(encoding="utf-8")
        self.assertIn("GetConnectionUnixProcessID", ext_js)
        self.assertIn("AttachOverlayAsync", ext_js)
        self.assertIn("SyncOverlayAsync", ext_js)
        self.assertIn("DetachOverlayAsync", ext_js)
        self.assertIn("Meta.MaximizeFlags", ext_js)
        self.assertIn("unmaximizeWindow", ext_js)
        self.assertIn("overlayActor.show()", ext_js)
        self.assertIn("_isAuthorizedCallerPid", ext_js)
        self.assertIn("get_previous_sibling", ext_js)
        # _findTargetInfo must validate _isAntigravityWindow before applying titleHint
        find_block = ext_js.split("_findTargetInfo(pid, titleHint) {", 1)[1].split("_attachTargetWindow(", 1)[0]
        self.assertLess(find_block.index("this._isAntigravityWindow(win)"), find_block.index("titleHint"))
        # GetTarget must be read-only
        get_target_block = ext_js.split("GetTarget(pid, titleHint) {", 1)[1].split("_isAuthorizedCallerPid(", 1)[0]
        self.assertNotIn("_attachTargetWindow", get_target_block)

    def test_kwin_tracker_js_behavior(self) -> None:
        if not shutil.which("node"):
            self.skipTest("node not available")
        tracker_js = Path(__file__).resolve().parent.parent / "kwin-script" / "tracker.js"
        harness = r"""
const fs = require("fs");
const vm = require("vm");
const assert = require("assert");

function makeSignal() {
    const handlers = [];
    return {
        connect(fn) { handlers.push(fn); },
        emit(...args) { for (const h of handlers) h(...args); },
    };
}

function makeWin(opts) {
    return Object.assign({
        caption: "",
        resourceClass: "",
        pid: 0,
        internalId: "w",
        minimized: false,
        deleted: false,
        skipTaskbar: false,
        onAllDesktops: false,
        desktops: [1],
        fullScreen: false,
        maximizeMode: 0,
        keepAbove: false,
        frameGeometry: { x: 0, y: 0, width: 1000, height: 700 },
        frameGeometryChanged: makeSignal(),
        minimizedChanged: makeSignal(),
        desktopsChanged: makeSignal(),
        closed: makeSignal(),
    }, opts);
}

const target = makeWin({
    internalId: "t1",
    pid: 1111,
    resourceClass: "antigravity",
    caption: "Antigravity",
    frameGeometry: { x: 100, y: 80, width: 1200, height: 800 },
});
const overlay = makeWin({
    internalId: "o1",
    pid: 2222,
    caption: "AntigravityBootAnimationOverlay",
    frameGeometry: { x: 0, y: 0, width: 400, height: 300 },
});
const other = makeWin({
    internalId: "other1",
    pid: 3333,
    resourceClass: "firefox",
    caption: "Firefox",
    frameGeometry: { x: 50, y: 50, width: 1500, height: 1000 },
});

const workspace = {
    currentDesktop: 1,
    activeWindow: target,
    stackingOrder: [other, target, overlay],
    windowList() { return [other, target, overlay]; },
    windowAdded: makeSignal(),
    windowRemoved: makeSignal(),
    windowActivated: makeSignal(),
    currentDesktopChanged: makeSignal(),
    stackingOrderChanged: makeSignal(),
};

const reports = [];
function callDBus(_bus, _path, _iface, method, payload) {
    if (method === "ReportTarget")
        reports.push(JSON.parse(payload));
}

const code = fs.readFileSync(process.argv[1], "utf8");
vm.runInNewContext(code, { workspace, callDBus, KWin: {} });

// 1. Initial sync: target found, overlay aligned, keepAbove = true
assert.strictEqual(reports.length, 1);
assert.strictEqual(reports[0].found, true);
assert.deepStrictEqual(
    [overlay.frameGeometry.x, overlay.frameGeometry.y, overlay.frameGeometry.width, overlay.frameGeometry.height],
    [100, 80, 1200, 800]
);
assert.strictEqual(overlay.keepAbove, true);

// 2. Move/resize target: overlay follows
target.frameGeometry = { x: 220, y: 140, width: 1100, height: 750 };
target.frameGeometryChanged.emit();
assert.strictEqual(reports[reports.length - 1].x, 220);
assert.strictEqual(overlay.frameGeometry.x, 220);
assert.strictEqual(overlay.frameGeometry.width, 1100);

// 3. Another window covers & activates above target: overlay drops keepAbove and minimizes
workspace.activeWindow = other;
workspace.stackingOrder = [target, overlay, other];
workspace.stackingOrderChanged.emit();
assert.strictEqual(overlay.keepAbove, false);
assert.strictEqual(overlay.minimized, true);
assert.strictEqual(reports[reports.length - 1].fullyCovered, true);

// 4. Target restored on top, then minimized -> found: false, overlay minimized
workspace.activeWindow = target;
workspace.stackingOrder = [other, target, overlay];
workspace.stackingOrderChanged.emit();
assert.strictEqual(overlay.keepAbove, true);
assert.strictEqual(overlay.minimized, false);
target.minimized = true;
target.minimizedChanged.emit();
assert.strictEqual(reports[reports.length - 1].found, false);
assert.strictEqual(overlay.keepAbove, false);
assert.strictEqual(overlay.minimized, true);

// 5. Unminimized, then switch to desktop 2 -> found: false, overlay minimized
target.minimized = false;
target.minimizedChanged.emit();
assert.strictEqual(reports[reports.length - 1].found, true);
assert.strictEqual(overlay.minimized, false);
workspace.currentDesktop = 2;
workspace.currentDesktopChanged.emit();
assert.strictEqual(reports[reports.length - 1].found, false);
assert.strictEqual(overlay.minimized, true);

// 6. Switch back to desktop 1, then close target -> found: false, overlay minimized
workspace.currentDesktop = 1;
workspace.currentDesktopChanged.emit();
assert.strictEqual(reports[reports.length - 1].found, true);
assert.strictEqual(overlay.minimized, false);
target.deleted = true;
target.closed.emit();
assert.strictEqual(reports[reports.length - 1].found, false);
assert.strictEqual(overlay.minimized, true);
"""
        res = subprocess.run(["node", "-e", harness, str(tracker_js)], capture_output=True, text=True)
        self.assertEqual(res.returncode, 0, f"stdout={res.stdout}\nstderr={res.stderr}")


class TrayAndX11Tests(unittest.TestCase):
    def test_x11_tracker_smoke(self) -> None:
        if not os.environ.get("DISPLAY"):
            self.skipTest("DISPLAY not set")
        tracker = X11Tracker()
        try:
            # Should return None or a TargetWindow without throwing ctypes errors
            _ = tracker.find_target(title_hint="__nonexistent_window_title__")
        finally:
            tracker.close()

    def test_tray_dbus_layout(self) -> None:
        import threading
        from gi.repository import Gio, GLib

        state = {
            "play_intro": True,
            "loop_background": True,
            "residual_alpha": 0.25,
            "intro_volume": 1.0,
            "playing": False,
            "in_intro": False,
            "can_pause": False,
            "paused": False,
        }
        noop = lambda *a, **k: None
        tray = TrayIcon(
            {
                "get_state": lambda: state,
                "toggle_intro": noop,
                "toggle_loop": noop,
                "set_alpha": noop,
                "set_volume": noop,
                "preview_intro": noop,
                "toggle_loop_now": noop,
                "toggle_pause": noop,
                "open_settings": noop,
                "open_config": noop,
                "uninstall": noop,
            }
        )
        loop = GLib.MainLoop()
        results: dict = {}

        def client_worker() -> None:
            try:
                bus = Gio.bus_get_sync(Gio.BusType.SESSION, None)
                layouts = []
                for pid in (0, 5, 6):
                    res = bus.call_sync(
                        tray.bus_name,
                        tray.MENU_PATH,
                        "com.canonical.dbusmenu",
                        "GetLayout",
                        GLib.Variant("(iias)", (pid, -1, [])),
                        None,
                        Gio.DBusCallFlags.NONE,
                        1500,
                        None,
                    )
                    layouts.append((pid, res.unpack()))
                pix_res = bus.call_sync(
                    tray.bus_name,
                    tray.SNI_PATH,
                    "org.freedesktop.DBus.Properties",
                    "Get",
                    GLib.Variant("(ss)", ("org.kde.StatusNotifierItem", "IconPixmap")),
                    None,
                    Gio.DBusCallFlags.NONE,
                    1500,
                    None,
                )
                results["layouts"] = layouts
                results["pixmaps"] = pix_res.unpack()[0]
            except Exception as exc:
                results["error"] = exc
            finally:
                GLib.idle_add(loop.quit)

        try:
            GLib.timeout_add(50, lambda: (threading.Thread(target=client_worker, daemon=True).start(), False)[1])
            GLib.timeout_add(4000, lambda: (loop.quit(), False)[1])
            loop.run()
            self.assertNotIn("error", results, repr(results.get("error")))
            for pid, (rev, layout) in results["layouts"]:
                self.assertGreaterEqual(rev, 1)
                self.assertEqual(layout[0], pid)
                self.assertGreater(len(layout[2]), 0)
            self.assertEqual(len(results["pixmaps"]), 3)
        finally:
            tray.close()

    def test_gnome_target_parser_and_fallback(self) -> None:
        self.assertIsNone(GnomeWaylandTracker._parse_target_json('{"found": false}'))
        tw = GnomeWaylandTracker._parse_target_json(
            '{"found": true, "id": "42", "pid": 1234, "x": 10, "y": 20, "width": 1200, "height": 800, "maximized": true, "coveredByOther": false, "fullyCovered": false}'
        )
        self.assertIsNotNone(tw)
        assert tw is not None
        self.assertEqual((tw.window_id, tw.pid, tw.width, tw.height, tw.maximized), ("42", 1234, 1200, 800, True))
        fb = FallbackTracker("test note")
        self.assertEqual(fb.status_note, "test note")
        self.assertFalse(fb.compositor_manages_geometry)
        self.assertTrue(GnomeWaylandTracker.compositor_manages_geometry if hasattr(GnomeWaylandTracker, "compositor_manages_geometry") else False)

    def test_ctypes_input_region(self) -> None:
        if not (os.environ.get("DISPLAY") or os.environ.get("WAYLAND_DISPLAY")):
            self.skipTest("no display server")
        import gi

        gi.require_version("Gtk", "4.0")
        from gi.repository import GLib, Gtk

        app = Gtk.Application(application_id="io.github.wynneceles.TestInputRegion", flags=0)
        errors: list[Exception] = []

        def on_act(a: Gtk.Application) -> None:
            win = Gtk.Window(application=a)
            win.set_default_size(200, 200)
            win.present()

            def apply_it() -> bool:
                try:
                    surf = win.get_surface()
                    self.assertIsNotNone(surf)
                    _set_surface_input_region(surf, True, 200, 200)
                    _set_surface_input_region(surf, False, 200, 200)
                except Exception as exc:
                    errors.append(exc)
                finally:
                    a.quit()
                return False

            GLib.timeout_add(150, apply_it)

        app.connect("activate", on_act)
        app.run(None)
        self.assertEqual(errors, [])


class MainArgsAndTrayLifecycleTests(unittest.TestCase):
    def test_x11_helper_must_not_replace_tracker_on_startup_or_reconnect(self):
        import main

        ctrl = main.Controller.__new__(main.Controller)
        ctrl.tracker = original = mock.Mock(spec=X11Tracker)
        ctrl._gnome_sub_id = 0
        ctrl._refresh_ui = mock.Mock()
        with mock.patch.dict(os.environ, {"XDG_SESSION_TYPE": "x11", "WAYLAND_DISPLAY": ""}), \
                mock.patch.object(main.Gio, "bus_get_sync") as bus, \
                mock.patch.object(main, "try_connect_gnome_tracker") as connect:
            ctrl._subscribe_gnome_helper_appearance()
            ctrl._upgrade_to_gnome_tracker()
            self.assertIs(ctrl.tracker, original)
            original.close.assert_not_called()
            bus.assert_not_called()
            connect.assert_not_called()

    def test_x11_init_failure_does_not_select_wayland_helper(self):
        import window_tracker

        with mock.patch.dict(os.environ, {"XDG_SESSION_TYPE": "x11", "WAYLAND_DISPLAY": "",
                                          "XDG_CURRENT_DESKTOP": "ubuntu:GNOME"}), \
                mock.patch.object(window_tracker, "X11Tracker", side_effect=RuntimeError("no X11")), \
                mock.patch.object(window_tracker, "GnomeWaylandTracker") as wayland:
            self.assertFalse(window_tracker.create_tracker().can_track_windows)
            wayland.assert_not_called()

    def test_wayland_helper_can_still_upgrade_fallback(self):
        import main

        ctrl = main.Controller.__new__(main.Controller)
        ctrl.tracker = FallbackTracker("waiting")
        ctrl._gnome_sub_id = 0
        ctrl._refresh_ui = mock.Mock()
        with mock.patch.dict(os.environ, {"XDG_SESSION_TYPE": "wayland"}), \
                mock.patch.object(main, "try_connect_gnome_tracker") as connect:
            ctrl._upgrade_to_gnome_tracker()
            self.assertIs(ctrl.tracker, connect.return_value)

    def test_parse_args_ignores_injected_flags(self) -> None:
        import main as agba_main

        with tempfile.TemporaryDirectory() as tmp:
            old_state = os.environ.get("XDG_STATE_HOME")
            os.environ["XDG_STATE_HOME"] = tmp
            try:
                args1 = agba_main.parse_args(["--remote-debugging-port=0"])
                self.assertFalse(args1.settings)

                args2 = agba_main.parse_args(["--settings", "--remote-debugging-port=0", "--extra-flag", "val"])
                self.assertTrue(args2.settings)

                log_file = Path(tmp) / "antigravity-boot-animation" / "log.txt"
                self.assertTrue(log_file.is_file())
                self.assertIn("--remote-debugging-port=0", log_file.read_text(encoding="utf-8"))
            finally:
                if old_state is None:
                    os.environ.pop("XDG_STATE_HOME", None)
                else:
                    os.environ["XDG_STATE_HOME"] = old_state

    def test_tray_retry_timer_cleaned_on_close(self) -> None:
        from gi.repository import GLib

        noop = lambda *a, **k: None
        state = {
            "play_intro": True,
            "loop_background": True,
            "residual_alpha": 0.25,
            "intro_volume": 1.0,
            "playing": False,
            "in_intro": False,
            "can_pause": False,
            "paused": False,
        }
        tray = TrayIcon(
            {
                "get_state": lambda: state,
                "toggle_intro": noop,
                "toggle_loop": noop,
                "set_alpha": noop,
                "set_volume": noop,
                "preview_intro": noop,
                "toggle_loop_now": noop,
                "toggle_pause": noop,
                "open_settings": noop,
                "open_config": noop,
                "uninstall": noop,
            }
        )
        try:
            tray._retry_timer_id = GLib.timeout_add_seconds(60, lambda: False)
            self.assertGreater(tray._retry_timer_id, 0)
        finally:
            tray.close()
        self.assertTrue(tray._closed)
        self.assertEqual(tray._retry_timer_id, 0)

    def test_gnome_target_appeared_ignores_own_pid(self) -> None:
        import main as agba_main

        with tempfile.TemporaryDirectory() as tmp:
            old_cfg = os.environ.get("XDG_CONFIG_HOME")
            old_state = os.environ.get("XDG_STATE_HOME")
            os.environ["XDG_CONFIG_HOME"] = tmp
            os.environ["XDG_STATE_HOME"] = tmp
            ctrl = None
            try:
                ctrl = agba_main.Controller(agba_main.parse_args(["--no-tray"]))
                # Tracker must not be created (nor KWin script loaded) before single-instance check
                self.assertIsNone(ctrl.tracker)
                started: list[TargetWindow] = []
                ctrl._start_show = lambda target, **kwargs: started.append(target)
                ctrl._on_gnome_target_appeared(
                    TargetWindow(window_id="999", pid=os.getpid(), x=0, y=0, width=405, height=654)
                )
                self.assertEqual(started, [])
            finally:
                if ctrl is not None and ctrl.tracker is not None:
                    ctrl.tracker.close()
                if old_cfg is None:
                    os.environ.pop("XDG_CONFIG_HOME", None)
                else:
                    os.environ["XDG_CONFIG_HOME"] = old_cfg
                if old_state is None:
                    os.environ.pop("XDG_STATE_HOME", None)
                else:
                    os.environ["XDG_STATE_HOME"] = old_state

        ext_js = (
            Path(__file__).resolve().parent.parent
            / "gnome-extension"
            / "antigravity-boot-animation@wynneceles.github.io"
            / "extension.js"
        ).read_text(encoding="utf-8")
        self.assertIn("antigravitybootanimation", ext_js)
        self.assertIn("wynneceles", ext_js)

    def test_watch_interval_idle_and_active(self) -> None:
        import main as agba_main

        with tempfile.TemporaryDirectory() as tmp:
            old_cfg = os.environ.get("XDG_CONFIG_HOME")
            old_state = os.environ.get("XDG_STATE_HOME")
            os.environ["XDG_CONFIG_HOME"] = tmp
            os.environ["XDG_STATE_HOME"] = tmp
            ctrl = None
            try:
                ctrl = agba_main.Controller(agba_main.parse_args(["--no-tray"]))
                ctrl.tracker = FallbackTracker("fallback")
                with mock.patch.object(ctrl.watcher, "poll", return_value=([], False)):
                    ctrl.watcher.active_pids = set()
                    ctrl._watch_tick()
                    self.assertEqual(ctrl._watch_interval_ms, agba_main._WATCH_IDLE_MS)
                    ctrl.watcher.active_pids = {4321}
                    ctrl._watch_tick()
                    self.assertEqual(ctrl._watch_interval_ms, agba_main._WATCH_ACTIVE_MS)
                # Fallback mode must never auto-launch full-screen overlay when antigravity launches
                with (
                    mock.patch.object(ctrl.watcher, "poll", return_value=([4321], False)),
                    mock.patch.object(ctrl, "_wait_and_start") as wait_start,
                ):
                    ctrl.watcher.active_pids = {4321}
                    ctrl._watch_tick()
                    wait_start.assert_not_called()
            finally:
                if ctrl is not None:
                    ctrl.quit()
                if old_cfg is None:
                    os.environ.pop("XDG_CONFIG_HOME", None)
                else:
                    os.environ["XDG_CONFIG_HOME"] = old_cfg
                if old_state is None:
                    os.environ.pop("XDG_STATE_HOME", None)
                else:
                    os.environ["XDG_STATE_HOME"] = old_state

    def test_controller_uninstall_uses_bash_and_notifies(self) -> None:
        import main as agba_main

        with tempfile.TemporaryDirectory() as tmp:
            old_cfg = os.environ.get("XDG_CONFIG_HOME")
            old_state = os.environ.get("XDG_STATE_HOME")
            os.environ["XDG_CONFIG_HOME"] = tmp
            os.environ["XDG_STATE_HOME"] = tmp
            ctrl = None
            try:
                ctrl = agba_main.Controller(agba_main.parse_args(["--no-tray"]))
                done_ev = threading.Event()
                recorded: dict = {}

                def fake_run(cmd, **_kwargs):
                    recorded["cmd"] = cmd
                    return subprocess.CompletedProcess(cmd, 0, stdout="", stderr="")

                def fake_notify(title, body, urgent=False):
                    recorded["notify"] = (title, body, urgent)
                    return True

                def fake_quit():
                    recorded["quit"] = True
                    done_ev.set()

                ctrl._notify_desktop = fake_notify
                ctrl.quit = fake_quit
                with (
                    mock.patch("main.subprocess.run", side_effect=fake_run),
                    mock.patch("main.GLib.idle_add", side_effect=lambda fn, *a: (fn(*a), 1)[1]),
                ):
                    ctrl.uninstall()
                    self.assertTrue(done_ev.wait(timeout=3.0))

                self.assertTrue(Path(recorded["cmd"][0]).name == "bash")
                self.assertIn("--from-app", recorded["cmd"])
                self.assertIn("--skip-pid", recorded["cmd"])
                self.assertIn("已卸载", recorded["notify"][0])
                self.assertFalse(recorded["notify"][2])
                self.assertTrue(recorded["quit"])

                # Failure path must report "卸载未完成"
                recorded.clear()
                ctrl._on_uninstall_finished(False, "恢复 GNOME 扩展状态失败")
                self.assertIn("卸载未完成", recorded["notify"][0])
                self.assertTrue(recorded["notify"][2])
            finally:
                if old_cfg is None:
                    os.environ.pop("XDG_CONFIG_HOME", None)
                else:
                    os.environ["XDG_CONFIG_HOME"] = old_cfg
                if old_state is None:
                    os.environ.pop("XDG_STATE_HOME", None)
                else:
                    os.environ["XDG_STATE_HOME"] = old_state

    def test_confirm_uninstall_defaults_cancel_and_notification_app_name(self) -> None:
        import main as agba_main

        src = (Path(__file__).resolve().parent.parent / "src" / "main.py").read_text(encoding="utf-8")
        self.assertNotIn('"Gemini 开机动画"', src)
        self.assertIn('"uninstall": self.confirm_uninstall', src)

        with tempfile.TemporaryDirectory() as tmp:
            old_cfg = os.environ.get("XDG_CONFIG_HOME")
            old_state = os.environ.get("XDG_STATE_HOME")
            os.environ["XDG_CONFIG_HOME"] = tmp
            os.environ["XDG_STATE_HOME"] = tmp
            try:
                ctrl = agba_main.Controller(agba_main.parse_args(["--no-tray"]))
                created: list[dict] = []

                class FakeAlertDialog:
                    def __init__(self) -> None:
                        self.state: dict = {"dlg": self}
                        created.append(self.state)

                    def set_message(self, m: str) -> None:
                        self.state["message"] = m

                    def set_detail(self, d: str) -> None:
                        self.state["detail"] = d

                    def set_buttons(self, b: list[str]) -> None:
                        self.state["buttons"] = b

                    def set_cancel_button(self, i: int) -> None:
                        self.state["cancel"] = i

                    def set_default_button(self, i: int) -> None:
                        self.state["default"] = i

                    def choose(self, parent, _cancellable, cb) -> None:
                        self.state["parent"] = parent
                        self.state["cb"] = cb

                    def choose_finish(self, res) -> int:
                        return int(res)

                with (
                    mock.patch.object(agba_main.Gtk, "AlertDialog", FakeAlertDialog),
                    mock.patch.object(ctrl, "uninstall") as uninst,
                ):
                    ctrl.confirm_uninstall()
                    self.assertEqual(len(created), 1)
                    self.assertEqual(created[0]["buttons"], ["取消", "卸载"])
                    self.assertEqual(created[0]["cancel"], 0)
                    self.assertEqual(created[0]["default"], 0)
                    # Cancel (0) must NOT uninstall
                    created[0]["cb"](created[0]["dlg"], 0)
                    uninst.assert_not_called()
                    # Confirm (1) must call uninstall
                    ctrl.confirm_uninstall()
                    created[1]["cb"](created[1]["dlg"], 1)
                    uninst.assert_called_once()
            finally:
                if old_cfg is None:
                    os.environ.pop("XDG_CONFIG_HOME", None)
                else:
                    os.environ["XDG_CONFIG_HOME"] = old_cfg
                if old_state is None:
                    os.environ.pop("XDG_STATE_HOME", None)
                else:
                    os.environ["XDG_STATE_HOME"] = old_state

    def test_cli_preview_delegate_failure_exits_nonzero(self) -> None:
        import io
        from gi.repository import GLib
        import main as agba_main

        with tempfile.TemporaryDirectory() as tmp:
            old_cfg = os.environ.get("XDG_CONFIG_HOME")
            old_state = os.environ.get("XDG_STATE_HOME")
            os.environ["XDG_CONFIG_HOME"] = tmp
            os.environ["XDG_STATE_HOME"] = tmp
            try:
                ctrl = agba_main.Controller(agba_main.parse_args(["--no-tray"]))
                ctrl.tracker = FallbackTracker("fallback")
                replies: list = []

                class FakeInv:
                    def return_value(self, val) -> None:
                        replies.append(val)

                with (
                    mock.patch.object(ctrl.tracker, "find_target", return_value=None),
                    mock.patch("main.GLib.idle_add", side_effect=lambda fn, *a: (fn(*a), 1)[1]),
                ):
                    ctrl._on_ctrl_method(None, None, None, None, "PreviewIntro", None, FakeInv())
                self.assertEqual(len(replies), 1)
                ok, msg = replies[0].unpack()
                self.assertFalse(ok)
                self.assertIn("没找到", msg)

                stderr_buf = io.StringIO()
                with (
                    mock.patch.object(agba_main.Controller, "_delegate_preview", return_value=(True, False, "没找到目标窗口")),
                    mock.patch("sys.stderr", stderr_buf),
                ):
                    rc = agba_main.main(["--preview"])
                self.assertEqual(rc, 1)
                self.assertIn("没找到目标窗口", stderr_buf.getvalue())
            finally:
                if old_cfg is None:
                    os.environ.pop("XDG_CONFIG_HOME", None)
                else:
                    os.environ["XDG_CONFIG_HOME"] = old_cfg
                if old_state is None:
                    os.environ.pop("XDG_STATE_HOME", None)
                else:
                    os.environ["XDG_STATE_HOME"] = old_state


class InstallerAndUninstallerTests(unittest.TestCase):
    @staticmethod
    def _extract_fn(script_path: Path, fn_name: str) -> str:
        lines = script_path.read_text(encoding="utf-8").splitlines()
        out: list[str] = []
        capturing = False
        for line in lines:
            if line.startswith(f"{fn_name}()"):
                capturing = True
            if capturing:
                out.append(line)
                if line == "}":
                    break
        return "\n".join(out)

    def test_has_gnome_shell_schema_pipefail_safe(self) -> None:
        linux_dir = Path(__file__).resolve().parent.parent
        with tempfile.TemporaryDirectory() as tmp:
            fake_gs = Path(tmp) / "fake-gsettings"
            fake_gs.write_text(
                "#!/usr/bin/env bash\n"
                "echo 'org.gnome.shell'\n"
                "for i in $(seq 1 5000); do echo \"org.example.schema.$i\"; done\n",
                encoding="utf-8",
            )
            fake_gs.chmod(0o755)
            for script_name in ("install.sh", "uninstall.sh"):
                fn_src = self._extract_fn(linux_dir / script_name, "has_gnome_shell_schema")
                res = subprocess.run(
                    [
                        "bash",
                        "-c",
                        f"set -euo pipefail\nGSETTINGS_BIN={json.dumps(str(fake_gs))}\n{fn_src}\nhas_gnome_shell_schema\n",
                    ],
                    capture_output=True,
                    text=True,
                )
                self.assertEqual(res.returncode, 0, f"{script_name}: {res.stderr}")

    def test_update_gsettings_ext_list_never_clears_on_error(self) -> None:
        linux_dir = Path(__file__).resolve().parent.parent
        for script_name in ("install.sh", "uninstall.sh"):
            fn_src = self._extract_fn(linux_dir / script_name, "update_gsettings_ext_list")
            self.assertIn("ast.literal_eval", fn_src)
            with tempfile.TemporaryDirectory() as tmp:
                tmp_path = Path(tmp)
                set_log = tmp_path / "set_calls.log"
                fake_gs = tmp_path / "fake-gsettings"
                fake_gs.write_text(
                    "#!/usr/bin/env bash\n"
                    "if [ \"$1\" = \"get\" ]; then\n"
                    "  if [ \"${FAKE_GS_MODE:-}\" = \"fail\" ]; then\n"
                    "    echo \"dconf error\" >&2\n"
                    "    exit 1\n"
                    "  elif [ \"${FAKE_GS_MODE:-}\" = \"bad\" ]; then\n"
                    "    echo \"corrupted {not_a_list\"\n"
                    "    exit 0\n"
                    "  elif [ \"${FAKE_GS_MODE:-}\" = \"nonlist\" ]; then\n"
                    "    echo \"123\"\n"
                    "    exit 0\n"
                    "  else\n"
                    "    echo \"['existing-a@ext', 'existing-b@ext']\"\n"
                    "    exit 0\n"
                    "  fi\n"
                    "elif [ \"$1\" = \"set\" ]; then\n"
                    f"  printf '%s\\n' \"$*\" >> {json.dumps(str(set_log))}\n"
                    "  exit 0\n"
                    "fi\n",
                    encoding="utf-8",
                )
                fake_gs.chmod(0o755)
                for bad_mode in ("fail", "bad", "nonlist"):
                    set_log.unlink(missing_ok=True)
                    env = os.environ.copy()
                    env["FAKE_GS_MODE"] = bad_mode
                    cmd = [
                        "bash",
                        "-c",
                        f"set -euo pipefail\nPY_BIN={json.dumps(sys.executable)}\n"
                        f"GSETTINGS_BIN={json.dumps(str(fake_gs))}\n"
                        f"{fn_src}\n"
                        "update_gsettings_ext_list enabled-extensions add antigravity-boot-animation@wynneceles.github.io\n",
                    ]
                    res = subprocess.run(cmd, env=env, capture_output=True, text=True)
                    self.assertNotEqual(res.returncode, 0, f"{script_name} {bad_mode} should fail")
                    self.assertFalse(set_log.exists(), f"{script_name} {bad_mode} called gsettings set!")
                    self.assertIn("跳过写入", res.stderr)

                # Valid list must preserve existing extensions on add
                set_log.unlink(missing_ok=True)
                res_ok = subprocess.run(
                    [
                        "bash",
                        "-c",
                        f"set -euo pipefail\nPY_BIN={json.dumps(sys.executable)}\n"
                        f"GSETTINGS_BIN={json.dumps(str(fake_gs))}\n"
                        f"{fn_src}\n"
                        "update_gsettings_ext_list enabled-extensions add antigravity-boot-animation@wynneceles.github.io\n",
                    ],
                    capture_output=True,
                    text=True,
                )
                self.assertEqual(res_ok.returncode, 0, res_ok.stderr)
                written = set_log.read_text(encoding="utf-8")
                self.assertIn("existing-a@ext", written)
                self.assertIn("existing-b@ext", written)
                self.assertIn("antigravity-boot-animation@wynneceles.github.io", written)

    def test_install_and_uninstall_isolated_spaces_quotes_and_restore(self) -> None:
        sys_gsettings = shutil.which("gsettings", path="/usr/bin:/usr/local/bin:/bin") or shutil.which("gsettings")
        if not (shutil.which("dbus-run-session") and sys_gsettings):
            self.skipTest("dbus-run-session or system gsettings unavailable")
        ffmpeg_exe = find_ffmpeg()
        if not ffmpeg_exe:
            self.skipTest("ffmpeg unavailable for tiny test video generation")

        linux_dir = Path(__file__).resolve().parent.parent

        with tempfile.TemporaryDirectory() as tmp:
            base = Path(tmp)
            home_dir = base / "my 'quoted' home"
            home_dir.mkdir(parents=True)
            intro_mp4 = base / "intro.mp4"
            loop_mp4 = base / "loop.mp4"
            subprocess.run(
                [
                    ffmpeg_exe, "-y", "-v", "error",
                    "-f", "lavfi", "-i", "color=c=black:s=64x64:d=0.2",
                    "-f", "lavfi", "-i", "anullsrc=r=44100:cl=mono",
                    "-t", "0.2", "-c:v", "libx264", "-c:a", "aac", str(intro_mp4),
                ],
                check=True,
            )
            subprocess.run(
                [
                    ffmpeg_exe, "-y", "-v", "error",
                    "-f", "lavfi", "-i", "color=c=black:s=64x64:d=0.2",
                    "-c:v", "libx264", str(loop_mp4),
                ],
                check=True,
            )

            custom_py_dir = base / "custom_py_bin"
            custom_py_dir.mkdir()
            custom_py = custom_py_dir / "python3"
            custom_py.symlink_to(sys.executable)

            xdg_data = home_dir / ".local" / "share"
            xdg_cfg = home_dir / ".config"
            xdg_cache = home_dir / ".cache"
            xdg_state = home_dir / ".local" / "state"

            env = os.environ.copy()
            env["HOME"] = str(home_dir)
            env["XDG_DATA_HOME"] = str(xdg_data)
            env["XDG_CONFIG_HOME"] = str(xdg_cfg)
            env["XDG_CACHE_HOME"] = str(xdg_cache)
            env["XDG_STATE_HOME"] = str(xdg_state)
            env["WAYLAND_DISPLAY"] = "wayland-0"
            env["XDG_CURRENT_DESKTOP"] = "ubuntu:GNOME"
            env["AGBA_FFMPEG"] = ffmpeg_exe
            env["AGBA_PYTHON"] = sys.executable

            gs = shlex.quote(sys_gsettings)
            install_cmd = shlex.join(["bash", str(linux_dir / "install.sh"), str(intro_mp4), str(loop_mp4), "--no-launch"])
            script = f"""
set -euo pipefail
env -u GSETTINGS_SCHEMA_DIR -u GSETTINGS_BACKEND {gs} set org.gnome.shell enabled-extensions "['keep-me@example.com']"
env -u GSETTINGS_SCHEMA_DIR -u GSETTINGS_BACKEND {gs} set org.gnome.shell disabled-extensions "['stay-disabled@example.com']"
{install_cmd}
echo "AFTER_INSTALL_EN=$(env -u GSETTINGS_SCHEMA_DIR -u GSETTINGS_BACKEND {gs} get org.gnome.shell enabled-extensions)"
echo "AFTER_INSTALL_DIS=$(env -u GSETTINGS_SCHEMA_DIR -u GSETTINGS_BACKEND {gs} get org.gnome.shell disabled-extensions)"
test -f "$XDG_DATA_HOME/icons/hicolor/128x128/apps/antigravity-boot-animation.png"
test -f "$XDG_STATE_HOME/antigravity-boot-animation/gnome-ext-state.json"
AGBA_PYTHON={shlex.quote(str(custom_py))} bash "$XDG_DATA_HOME/antigravity-boot-animation/uninstall.sh" --from-app --skip-pid 999999
echo "AFTER_UNINSTALL_EN=$(env -u GSETTINGS_SCHEMA_DIR -u GSETTINGS_BACKEND {gs} get org.gnome.shell enabled-extensions)"
echo "AFTER_UNINSTALL_DIS=$(env -u GSETTINGS_SCHEMA_DIR -u GSETTINGS_BACKEND {gs} get org.gnome.shell disabled-extensions)"
"""
            # Check desktop Exec quoting BEFORE uninstall removes files: insert python check or split into two commands inside one dbus-run-session
            desktop_check_script = script.replace(
                "AGBA_PYTHON=",
                f"{shlex.quote(sys.executable)} -c '\n"
                "import sys\n"
                "from pathlib import Path\n"
                "import gi; gi.require_version(\"Gio\", \"2.0\"); from gi.repository import GLib\n"
                "data = Path(sys.argv[1]); cfg = Path(sys.argv[2])\n"
                "expected = str(data / \"antigravity-boot-animation\" / \"antigravity-boot-animation\")\n"
                "for p, want_args in [(data / \"applications\" / \"antigravity-boot-animation.desktop\", [expected, \"--settings\"]), (cfg / \"autostart\" / \"antigravity-boot-animation.desktop\", [expected])]:\n"
                "    kf = GLib.KeyFile(); kf.load_from_file(str(p), GLib.KeyFileFlags.NONE)\n"
                "    ok, argv = GLib.shell_parse_argv(kf.get_string(\"Desktop Entry\", \"Exec\"))\n"
                "    assert ok and argv == want_args, (p, argv, want_args)\n"
                "' \"$XDG_DATA_HOME\" \"$XDG_CONFIG_HOME\"\nAGBA_PYTHON=",
            )
            res = subprocess.run(
                ["dbus-run-session", "--", "bash", "-c", desktop_check_script],
                env=env,
                capture_output=True,
                text=True,
            )
            self.assertEqual(res.returncode, 0, f"stdout={res.stdout}\nstderr={res.stderr}")
            self.assertIn("AFTER_INSTALL_EN=['keep-me@example.com', 'antigravity-boot-animation@wynneceles.github.io']", res.stdout)
            self.assertIn("AFTER_UNINSTALL_EN=['keep-me@example.com']", res.stdout)
            self.assertIn("AFTER_UNINSTALL_DIS=['stay-disabled@example.com']", res.stdout)
            # Confirm no files left behind
            self.assertFalse((xdg_cfg / "autostart" / "antigravity-boot-animation.desktop").exists())
            self.assertFalse((xdg_data / "applications" / "antigravity-boot-animation.desktop").exists())
            self.assertFalse((home_dir / ".local" / "bin" / "antigravity-boot-animation").exists())
            self.assertFalse((xdg_data / "gnome-shell" / "extensions" / "antigravity-boot-animation@wynneceles.github.io").exists())
            self.assertFalse((xdg_data / "antigravity-boot-animation").exists())
            self.assertFalse((xdg_cfg / "antigravity-boot-animation").exists())
            self.assertFalse((xdg_cache / "antigravity-boot-animation").exists())
            self.assertFalse((xdg_state / "antigravity-boot-animation").exists())

    def test_uninstall_preserves_state_and_fails_when_gnome_restore_fails(self) -> None:
        linux_dir = Path(__file__).resolve().parent.parent
        with tempfile.TemporaryDirectory() as tmp:
            base = Path(tmp)
            fake_bin = base / "bin"
            fake_bin.mkdir()
            fake_gs = fake_bin / "gsettings"
            fake_gs.write_text(
                "#!/bin/bash\n"
                "if [ \"$1\" = \"list-schemas\" ]; then\n"
                "  echo 'org.gnome.shell'\n"
                "  exit 0\n"
                "elif [ \"$1\" = \"get\" ]; then\n"
                "  echo 'dconf unavailable' >&2\n"
                "  exit 1\n"
                "fi\n"
                "exit 1\n",
                encoding="utf-8",
            )
            fake_gs.chmod(0o755)
            for tool in ("bash", "env", "python3", "rm", "tr", "awk", "ps", "grep", "cat", "sed", "dirname", "mkdir"):
                p = shutil.which(tool)
                if p and not (fake_bin / tool).exists():
                    (fake_bin / tool).symlink_to(p)

            home_dir = base / "home"
            xdg_data = home_dir / ".local" / "share"
            xdg_cfg = home_dir / ".config"
            xdg_cache = home_dir / ".cache"
            xdg_state = home_dir / ".local" / "state"
            ext_dir = xdg_data / "gnome-shell" / "extensions" / "antigravity-boot-animation@wynneceles.github.io"
            state_dir = xdg_state / "antigravity-boot-animation"
            ext_dir.mkdir(parents=True)
            state_dir.mkdir(parents=True)
            (ext_dir / "extension.js").write_text("// ext", encoding="utf-8")
            state_file = state_dir / "gnome-ext-state.json"
            state_file.write_text('{"in_enabled": true, "in_disabled": false}\n', encoding="utf-8")

            env = os.environ.copy()
            env["HOME"] = str(home_dir)
            env["XDG_DATA_HOME"] = str(xdg_data)
            env["XDG_CONFIG_HOME"] = str(xdg_cfg)
            env["XDG_CACHE_HOME"] = str(xdg_cache)
            env["XDG_STATE_HOME"] = str(xdg_state)
            env["AGBA_PYTHON"] = sys.executable
            env["PATH"] = str(fake_bin)
            patched_uninst = base / "uninstall_test.sh"
            patched_uninst.write_text(
                (linux_dir / "uninstall.sh").read_text(encoding="utf-8").replace(
                    'for cand in "/usr/bin/$name" "/usr/local/bin/$name" "/bin/$name"',
                    f'for cand in {json.dumps(str(fake_bin))}/"$name"',
                ),
                encoding="utf-8",
            )
            patched_uninst.chmod(0o755)

            res = subprocess.run(
                ["bash", str(patched_uninst), "--from-app", "--skip-pid", "999999"],
                env=env,
                capture_output=True,
                text=True,
            )
            self.assertNotEqual(res.returncode, 0, f"stdout={res.stdout}\nstderr={res.stderr}")
            self.assertIn("卸载未完成", res.stderr)
            self.assertTrue(state_file.is_file(), "gnome-ext-state.json must be preserved on restore failure")
            self.assertTrue(ext_dir.is_dir(), "extension directory must be preserved on restore failure")

    def test_uninstall_preserves_state_and_fails_when_gsettings_missing(self) -> None:
        linux_dir = Path(__file__).resolve().parent.parent
        with tempfile.TemporaryDirectory() as tmp:
            base = Path(tmp)
            fake_bin = base / "bin"
            fake_bin.mkdir()
            for tool in ("bash", "env", "python3", "rm", "tr", "awk", "ps", "grep", "cat", "sed", "dirname", "mkdir"):
                p = shutil.which(tool)
                if p and not (fake_bin / tool).exists():
                    (fake_bin / tool).symlink_to(p)

            home_dir = base / "home"
            xdg_data = home_dir / ".local" / "share"
            xdg_cfg = home_dir / ".config"
            xdg_cache = home_dir / ".cache"
            xdg_state = home_dir / ".local" / "state"
            ext_dir = xdg_data / "gnome-shell" / "extensions" / "antigravity-boot-animation@wynneceles.github.io"
            state_dir = xdg_state / "antigravity-boot-animation"
            ext_dir.mkdir(parents=True)
            state_dir.mkdir(parents=True)
            (ext_dir / "extension.js").write_text("// ext", encoding="utf-8")
            state_file = state_dir / "gnome-ext-state.json"
            state_file.write_text('{"in_enabled": true, "in_disabled": false}\n', encoding="utf-8")

            env = os.environ.copy()
            env["HOME"] = str(home_dir)
            env["XDG_DATA_HOME"] = str(xdg_data)
            env["XDG_CONFIG_HOME"] = str(xdg_cfg)
            env["XDG_CACHE_HOME"] = str(xdg_cache)
            env["XDG_STATE_HOME"] = str(xdg_state)
            env["AGBA_PYTHON"] = sys.executable
            env["PATH"] = str(fake_bin)
            patched_uninst = base / "uninstall_missing_gs.sh"
            patched_uninst.write_text(
                (linux_dir / "uninstall.sh").read_text(encoding="utf-8").replace(
                    'for cand in "/usr/bin/$name" "/usr/local/bin/$name" "/bin/$name"',
                    f'for cand in {json.dumps(str(fake_bin))}/"$name"',
                ),
                encoding="utf-8",
            )
            patched_uninst.chmod(0o755)

            res = subprocess.run(
                ["bash", str(patched_uninst), "--from-app", "--skip-pid", "999999"],
                env=env,
                capture_output=True,
                text=True,
            )
            self.assertNotEqual(res.returncode, 0, f"stdout={res.stdout}\nstderr={res.stderr}")
            self.assertIn("gsettings", res.stderr)
            self.assertIn("卸载未完成", res.stderr)
            self.assertTrue(state_file.is_file(), "gnome-ext-state.json must be preserved when gsettings is missing")
            self.assertTrue(ext_dir.is_dir(), "extension directory must be preserved when gsettings is missing")


class TrackerAndPowerTests(unittest.TestCase):
    def test_x11_error_handler_and_restack_no_crash(self) -> None:
        if not os.environ.get("DISPLAY"):
            self.skipTest("DISPLAY not set")
        tracker = X11Tracker()
        try:
            import ctypes
            from window_tracker import _XWindowAttributes
            attrs = _XWindowAttributes()
            # Trigger BadWindow asynchronously and flush synchronously; error handler must catch it
            tracker.x11.XGetWindowAttributes(tracker.dpy, 0x0DEADBEF, ctypes.byref(attrs))
            tracker._send_restack_window(0x0DEADBEF, tracker.root)
            tracker.x11.XSync(tracker.dpy, 0)
        finally:
            tracker.close()

    def test_hyprland_socket_ipc_workspace_and_dedup(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            sock_dir = Path(tmp) / "hypr" / "test_sig"
            sock_dir.mkdir(parents=True)
            sock_path = sock_dir / ".socket.sock"

            state = {
                "active_ws": 1,
                "win_x": 120,
                "win_y": 90,
                "batches": [],
            }
            stop_ev = threading.Event()
            srv = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
            srv.bind(str(sock_path))
            srv.listen(8)
            srv.settimeout(0.1)

            def serve() -> None:
                while not stop_ev.is_set():
                    try:
                        conn, _ = srv.accept()
                    except socket.timeout:
                        continue
                    except OSError:
                        break
                    with conn:
                        req = conn.recv(4096).decode("utf-8", "replace")
                        if req == "j/version":
                            resp = '{"tag":"v0.45.0"}'
                        elif req == "j/monitors":
                            resp = json.dumps([{"id": 0, "activeWorkspace": {"id": state["active_ws"], "name": str(state["active_ws"])}}])
                        elif req == "j/clients":
                            resp = json.dumps([
                                {
                                    "address": "0xabc",
                                    "mapped": True,
                                    "hidden": False,
                                    "workspace": {"id": 1, "name": "1"},
                                    "floating": False,
                                    "fullscreen": 0,
                                    "at": [state["win_x"], state["win_y"]],
                                    "size": [1280, 800],
                                    "class": "antigravity",
                                    "title": "Antigravity",
                                    "pid": 7777,
                                    "focusHistoryID": 0,
                                }
                            ])
                        elif req.startswith("[[BATCH]]"):
                            state["batches"].append(req)
                            resp = "okok"
                        else:
                            resp = "{}"
                        conn.sendall(resp.encode("utf-8"))

            t = threading.Thread(target=serve, daemon=True)
            t.start()
            old_rt = os.environ.get("XDG_RUNTIME_DIR")
            old_sig = os.environ.get("HYPRLAND_INSTANCE_SIGNATURE")
            os.environ["XDG_RUNTIME_DIR"] = tmp
            os.environ["HYPRLAND_INSTANCE_SIGNATURE"] = "test_sig"
            try:
                tracker = HyprlandTracker()
                tw1 = tracker.find_target()
                self.assertIsNotNone(tw1)
                assert tw1 is not None
                self.assertEqual((tw1.x, tw1.y, tw1.width, tw1.height), (120, 90, 1280, 800))

                # Sync twice at identical geometry -> only 1 batch IPC call
                tracker.sync_overlay(None, tw1, True)
                tracker.sync_overlay(None, tw1, True)
                self.assertEqual(len(state["batches"]), 1)

                # Move window -> sends 1 more batch IPC call
                state["win_x"] = 240
                tw2 = tracker.find_target()
                self.assertIsNotNone(tw2)
                assert tw2 is not None
                tracker.sync_overlay(None, tw2, True)
                self.assertEqual(len(state["batches"]), 2)
                self.assertIn("movewindowpixel exact 240 90", state["batches"][-1])

                # Switch monitor to workspace 2 -> find_target returns None (overlay hides)
                state["active_ws"] = 2
                self.assertIsNone(tracker.find_target())
            finally:
                stop_ev.set()
                t.join(timeout=1.0)
                srv.close()
                if old_rt is None:
                    os.environ.pop("XDG_RUNTIME_DIR", None)
                else:
                    os.environ["XDG_RUNTIME_DIR"] = old_rt
                if old_sig is None:
                    os.environ.pop("HYPRLAND_INSTANCE_SIGNATURE", None)
                else:
                    os.environ["HYPRLAND_INSTANCE_SIGNATURE"] = old_sig

    def test_hyprland_socket_fallback_and_cache_after_success(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            sock_dir = Path(tmp) / "hypr" / "dead_sig"
            sock_dir.mkdir(parents=True)
            dead_sock = sock_dir / ".socket.sock"
            s = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
            s.bind(str(dead_sock))
            s.close()

            old_rt = os.environ.get("XDG_RUNTIME_DIR")
            old_sig = os.environ.get("HYPRLAND_INSTANCE_SIGNATURE")
            os.environ["XDG_RUNTIME_DIR"] = tmp
            os.environ["HYPRLAND_INSTANCE_SIGNATURE"] = "dead_sig"
            try:
                calls: list[list[str]] = []
                fail_batch = {"fail": True}

                def fake_check_output(args, **_kwargs):
                    calls.append(list(args))
                    if args[:2] == ["hyprctl", "version"]:
                        return '{"tag":"v0.45.0"}'
                    if args[:2] == ["hyprctl", "--batch"]:
                        if fail_batch["fail"]:
                            raise subprocess.CalledProcessError(1, args)
                        return "ok"
                    return "[]"

                with mock.patch("window_tracker.subprocess.check_output", side_effect=fake_check_output):
                    tracker = HyprlandTracker()
                    tw = TargetWindow(window_id="0x1", pid=1234, x=10, y=20, width=800, height=600)
                    tracker.sync_overlay(None, tw, True)
                    self.assertIsNone(tracker._last_sync_state)
                    fail_batch["fail"] = False
                    tracker.sync_overlay(None, tw, True)
                    self.assertIsNotNone(tracker._last_sync_state)
                    batch_calls = [c for c in calls if c[:2] == ["hyprctl", "--batch"]]
                    self.assertEqual(len(batch_calls), 2)
                    tracker.sync_overlay(None, tw, True)
                    batch_calls = [c for c in calls if c[:2] == ["hyprctl", "--batch"]]
                    self.assertEqual(len(batch_calls), 2)

                    # Partial batch failure (e.g. "okWindow not foundok") must NOT cache _last_sync_state
                    tracker._last_sync_state = None
                    with mock.patch.object(tracker, "_ipc_raw", return_value="okWindow not foundok"):
                        tracker.sync_overlay(None, tw, True)
                        self.assertIsNone(tracker._last_sync_state)
                    with mock.patch.object(tracker, "_ipc_raw", return_value="okokok"):
                        tracker.sync_overlay(None, tw, True)
                        self.assertIsNotNone(tracker._last_sync_state)
            finally:
                if old_rt is None:
                    os.environ.pop("XDG_RUNTIME_DIR", None)
                else:
                    os.environ["XDG_RUNTIME_DIR"] = old_rt
                if old_sig is None:
                    os.environ.pop("HYPRLAND_INSTANCE_SIGNATURE", None)
                else:
                    os.environ["HYPRLAND_INSTANCE_SIGNATURE"] = old_sig

    def test_x11_sync_uses_cached_shape_without_stack_queries(self) -> None:
        tracker = X11Tracker.__new__(X11Tracker)
        tracker.x11 = mock.MagicMock()
        tracker.dpy = 1
        tracker.root = 10
        tracker._atoms = {}
        tracker._above_state = {100: False}
        tracker._last_geom = {100: (0, 0, 800, 600)}
        tracker._restack_state = {100: (200, 100.0)}
        tracker._overlay_xid = lambda _w: 100
        tw = TargetWindow(window_id="200", pid=123, x=0, y=0, width=800, height=600, covered_by_other=True, fully_covered=False)

        tracker._last_shape = {}
        tracker._direct_xid = None
        tracker._watch_target = mock.Mock()
        tracker.xext = mock.Mock()
        with mock.patch.object(tracker, "_get_prop_ulongs", return_value=[]) as get_prop:
            tracker.sync_overlay(None, tw, True)
            tracker.sync_overlay(None, tw, True)
            for call in get_prop.call_args_list:
                self.assertNotIn(call.args[1], ("_NET_CLIENT_LIST_STACKING", "_NET_CLIENT_LIST"))
            tracker.xext.XShapeCombineRectangles.assert_called_once()
        tracker._watch_target.assert_called_with(200)  # follows a replaced main window

    def test_gnome_tracker_reattaches_on_name_owner_changed(self) -> None:
        import gi
        gi.require_version("GLib", "2.0")
        from gi.repository import GLib

        tracker = GnomeWaylandTracker.__new__(GnomeWaylandTracker)
        tracker.proxy = mock.MagicMock()
        tracker._bus = None
        tracker._signal_hid = 0
        tracker._owner_sub_id = 0
        tracker._target_appeared_cb = None
        tracker._reappeared_cb = None
        tracker._attached_info = None
        tracker._last_sync_state = None

        tw = TargetWindow(window_id="1", pid=9999, x=0, y=0, width=800, height=600)
        tracker.attach_overlay(None, tw, title_hint="demo")
        self.assertEqual(tracker.proxy.call_sync.call_count, 1)
        tracker.sync_overlay(None, tw, True, title_hint="demo")
        tracker.sync_overlay(None, tw, True, title_hint="demo")
        self.assertEqual(tracker.proxy.call.call_count, 1)

        with mock.patch("window_tracker.GLib.idle_add", side_effect=lambda fn, *a: (fn(*a), 1)[1]):
            tracker._on_name_owner_changed(None, None, None, None, None, GLib.Variant("(sss)", ("n", ":1.1", "")))
            self.assertEqual(tracker.proxy.call_sync.call_count, 1)
            tracker._on_name_owner_changed(None, None, None, None, None, GLib.Variant("(sss)", ("n", "", ":1.2")))
            self.assertEqual(tracker.proxy.call_sync.call_count, 2)
            reattached: list[bool] = []
            tracker.subscribe_extension_reappeared(lambda: reattached.append(True))
            tracker._on_name_owner_changed(None, None, None, None, None, GLib.Variant("(sss)", ("n", ":1.2", ":1.3")))
            self.assertEqual(reattached, [True])

    def test_gnome_tracker_retries_attach_and_caches_sync_only_on_success(self) -> None:
        tracker = GnomeWaylandTracker.__new__(GnomeWaylandTracker)
        tracker.proxy = mock.MagicMock()
        tracker._bus = None
        tracker._signal_hid = 0
        tracker._owner_sub_id = 0
        tracker._target_appeared_cb = None
        tracker._reappeared_cb = None
        tracker._attached_info = None
        tracker._last_sync_state = None

        tw = TargetWindow(window_id="1", pid=9999, x=0, y=0, width=800, height=600)

        # Attach failure schedules retry and prevents SyncOverlay caching until attached
        tracker.proxy.call_sync.side_effect = RuntimeError("extension not ready")
        scheduled: list[tuple[int, object]] = []
        with mock.patch("window_tracker.GLib.timeout_add", side_effect=lambda ms, fn: (scheduled.append((ms, fn)), 77)[1]):
            tracker.attach_overlay(None, tw, title_hint="demo")
        self.assertTrue(tracker._needs_reattach)
        self.assertEqual(len(scheduled), 1)
        self.assertEqual(scheduled[0][0], GnomeWaylandTracker._ATTACH_RETRY_MS)

        # While _needs_reattach is True (within retry window), sync_overlay does not dispatch SyncOverlay
        tracker.sync_overlay(None, tw, False, title_hint="demo")
        self.assertEqual(tracker.proxy.call.call_count, 0)
        self.assertIsNone(tracker._last_sync_state)

        # Retry succeeds -> clears _needs_reattach and dispatches SyncOverlay for desired visible=False
        tracker.proxy.call_sync.side_effect = None
        tracker._retry_attach()
        self.assertFalse(tracker._needs_reattach)
        self.assertEqual(tracker.proxy.call.call_count, 1)
        self.assertIsNone(tracker._last_sync_state)  # Not cached until callback succeeds

        # Async callback failure does NOT cache _last_sync_state, so next sync_overlay retries
        cb = tracker.proxy.call.call_args[0][5]
        tracker.proxy.call_finish.side_effect = RuntimeError("dbus timeout")
        cb(tracker.proxy, mock.MagicMock())
        self.assertIsNone(tracker._last_sync_state)

        tracker.sync_overlay(None, tw, False, title_hint="demo")
        self.assertEqual(tracker.proxy.call.call_count, 2)
        cb2 = tracker.proxy.call.call_args[0][5]
        tracker.proxy.call_finish.side_effect = None
        cb2(tracker.proxy, mock.MagicMock())
        self.assertEqual(tracker._last_sync_state, (9999, "demo", False))

        # Subsequent identical sync_overlay is deduplicated
        tracker.sync_overlay(None, tw, False, title_hint="demo")
        self.assertEqual(tracker.proxy.call.call_count, 2)

    def _bare_gnome_tracker(self) -> GnomeWaylandTracker:
        tracker = GnomeWaylandTracker.__new__(GnomeWaylandTracker)
        tracker.proxy = mock.MagicMock()
        tracker._bus = None
        tracker._signal_hid = 0
        tracker._owner_sub_id = 0
        tracker._target_appeared_cb = None
        tracker._reappeared_cb = None
        tracker._attached_info = None
        tracker._last_sync_state = None
        return tracker

    def test_gnome_sync_not_swallowed_while_other_request_in_flight(self) -> None:
        tracker = self._bare_gnome_tracker()
        tw = TargetWindow(window_id="1", pid=9999, x=0, y=0, width=800, height=600)
        visible = (9999, "demo", True)

        # Visible confirmed
        tracker.sync_overlay(None, tw, True, title_hint="demo")
        tracker.proxy.call.call_args[0][5](tracker.proxy, mock.MagicMock())
        self.assertEqual(tracker._last_sync_state, visible)

        # Hide in flight, then show again before the hide reply: show must still be sent
        tracker.sync_overlay(None, tw, False, title_hint="demo")
        hide_cb = tracker.proxy.call.call_args[0][5]
        tracker.sync_overlay(None, tw, True, title_hint="demo")
        self.assertEqual(tracker.proxy.call.call_count, 3)
        show_cb = tracker.proxy.call.call_args[0][5]

        # Late hide reply must not overwrite the newer request
        hide_cb(tracker.proxy, mock.MagicMock())
        self.assertEqual(tracker._last_sync_state, visible)
        self.assertNotEqual(tracker._last_sync_state, (9999, "demo", False))
        show_cb(tracker.proxy, mock.MagicMock())
        self.assertEqual(tracker._last_sync_state, visible)

        # A stale "Not overlay owner" reply must not trigger a reattach
        tracker.sync_overlay(None, tw, False, title_hint="demo")
        stale_cb = tracker.proxy.call.call_args[0][5]
        tracker.sync_overlay(None, tw, True, title_hint="demo")
        newer_cb = tracker.proxy.call.call_args[0][5]
        tracker.proxy.call_finish.side_effect = RuntimeError("Not overlay owner")
        stale_cb(tracker.proxy, mock.MagicMock())
        tracker.proxy.call_finish.side_effect = None
        self.assertFalse(tracker._needs_reattach)
        newer_cb(tracker.proxy, mock.MagicMock())
        self.assertEqual(tracker._last_sync_state, visible)

        # A timed-out hide (which may have taken effect) clears the cache so the next show is resent
        tracker.sync_overlay(None, tw, False, title_hint="demo")
        timeout_cb = tracker.proxy.call.call_args[0][5]
        tracker.proxy.call_finish.side_effect = RuntimeError("dbus timeout")
        timeout_cb(tracker.proxy, mock.MagicMock())
        tracker.proxy.call_finish.side_effect = None
        self.assertIsNone(tracker._last_sync_state)
        tracker.sync_overlay(None, tw, True, title_hint="demo")
        self.assertEqual(tracker.proxy.call.call_count, 7)

        # A dispatch that raises synchronously also clears the cache
        tracker.proxy.call.call_args[0][5](tracker.proxy, mock.MagicMock())
        tracker.proxy.call.side_effect = RuntimeError("bus gone")
        tracker.sync_overlay(None, tw, False, title_hint="demo")
        tracker.proxy.call.side_effect = None
        self.assertIsNone(tracker._last_sync_state)
        self.assertIsNone(tracker._in_flight_sync)

    def test_gnome_attach_keeps_retrying_slowly_after_max(self) -> None:
        tracker = self._bare_gnome_tracker()
        tw = TargetWindow(window_id="1", pid=9999, x=0, y=0, width=800, height=600)
        tracker.proxy.call_sync.side_effect = RuntimeError("extension not ready")
        delays: list[int] = []

        def fake_timeout_add(ms, fn):
            delays.append(ms)
            return 77

        with mock.patch("window_tracker.GLib.timeout_add", side_effect=fake_timeout_add):
            tracker.attach_overlay(None, tw, title_hint="demo")
            for _ in range(GnomeWaylandTracker._MAX_ATTACH_RETRIES + 2):
                tracker._attach_retry_timer_id = 0
                tracker._retry_attach()
        fast = GnomeWaylandTracker._ATTACH_RETRY_MS
        slow = GnomeWaylandTracker._SLOW_ATTACH_RETRY_MS
        n = GnomeWaylandTracker._MAX_ATTACH_RETRIES
        self.assertEqual(delays, [fast] * (n - 1) + [slow] * (len(delays) - n + 1))
        self.assertGreater(len(delays), GnomeWaylandTracker._MAX_ATTACH_RETRIES)
        self.assertTrue(tracker._needs_reattach)

    def test_fallback_tracker_non_fullscreen(self) -> None:
        fb = FallbackTracker("no backend")
        self.assertFalse(fb.can_track_windows)
        self.assertFalse(fb.supports_loop_background)
        tw = fb.find_target(target_pid=4242)
        self.assertIsNotNone(tw)
        assert tw is not None
        self.assertFalse(tw.maximized)
        self.assertLessEqual(tw.width, 960)
        self.assertLessEqual(tw.height, 540)

    @mock.patch("player.log")
    @mock.patch("player.GLib.timeout_add")
    def test_skip_crossfades_and_drag_hides_fading_intro(self, timer, _log):
        timer.side_effect = range(101, 120)
        show = Show.__new__(Show)
        show.config = Config()
        show.phase = Phase.INTRO
        show._supports_loop_background = show._last_visible = True
        show._sleeping = show._fully_covered = show.paused = False
        show._drag_quiet = show._loop_is_playing = False
        show._pos_timer_id = show._intro_bus_watch_id = show._drag_quiet_timer_id = 0
        show._alpha_timer_id = show._intro_fade_timer_id = show._vol_timer_id = 0
        show._current_alpha = show._current_volume = 1.0
        show._set_click_through = mock.Mock()
        show.sub_view = mock.Mock(alpha=0.5)
        show.video_frame = mock.Mock()
        show.skip_button = mock.Mock()
        show.intro_picture = picture = mock.Mock()
        picture.get_opacity.return_value = 1.0
        show.intro_sink = mock.Mock()
        show.intro_paintable = mock.Mock()
        show._first_frame_handler = 24
        show.intro_bin = intro = mock.Mock()
        intro.get_property.return_value = 1.0
        show.loop_bin = mock.Mock()
        show.skip_intro()
        show.skip_intro()
        # Picture and sound fade instead of being cut; the loop already runs below.
        self.assertIs(show.intro_bin, intro)
        intro.set_state.assert_not_called()
        self.assertEqual(show._current_alpha, 1.0)
        self.assertTrue(show._intro_fade_timer_id and show._vol_timer_id and show._alpha_timer_id)
        self.assertTrue(show._loop_is_playing)
        volume_timer = show._vol_timer_id
        with mock.patch("player.GLib.source_remove"):
            show._begin_drag_quiet()
        picture.set_visible.assert_called_once_with(False)
        self.assertEqual(show._vol_timer_id, volume_timer)  # sound keeps fading
        self.assertFalse(show._loop_is_playing)
        show.video_frame.set_opacity.assert_called_once_with(show.config.residual_alpha)

    def test_decoder_prefers_hardware_and_falls_back_to_software(self):
        import player
        Gst = player.Gst

        def factory(*kinds):
            # Same rule as GStreamer: element types are ORed, then the media type filters.
            media = int(Gst.ELEMENT_FACTORY_TYPE_MEDIA_VIDEO)
            have = {int(k) for k in kinds}

            def is_type(wanted):
                wanted = int(wanted)
                types = [k for k in have if k != media and k & wanted]
                wants_type = bool(wanted & ~media)
                return (bool(types) or not wants_type) and (not wanted & media or media in have)

            return mock.Mock(list_is_type=is_type)

        video = (Gst.ELEMENT_FACTORY_TYPE_DECODER, Gst.ELEMENT_FACTORY_TYPE_MEDIA_VIDEO)
        soft = factory(*video)
        hard = factory(*video, Gst.ELEMENT_FACTORY_TYPE_HARDWARE)
        audio = factory(Gst.ELEMENT_FACTORY_TYPE_DECODER)
        for has_hw, software_only, expected in (
            (True, False, (2, 0, 0)),   # hardware available: skip software
            (False, False, (0, 0, 0)),  # none available: software must stay usable
            (True, True, (0, 2, 0)),    # retry after a hardware error
        ):
            with mock.patch.object(player, "_has_hardware_decoder", return_value=has_hw):
                got = tuple(player._select_decoder(None, None, None, f, software_only) for f in (soft, hard, audio))
            self.assertEqual(got, expected, (has_hw, software_only))
        # Detection itself: a software decoder alone must not count as hardware.
        for found, expected in (([soft], False), ([], False), ([soft, hard], True)):
            with mock.patch.object(Gst.ElementFactory, "list_get_elements", return_value=found), \
                    mock.patch.object(Gst.ElementFactory, "list_filter", side_effect=lambda f, *_: f):
                self.assertIs(player._has_hardware_decoder(None), expected)

    def test_real_registry_software_only_is_not_hardware(self):
        from player import Gst, _has_hardware_decoder
        Gst.init(None)
        kind = Gst.ELEMENT_FACTORY_TYPE_DECODER | Gst.ELEMENT_FACTORY_TYPE_MEDIA_VIDEO
        every = Gst.ElementFactory.list_get_elements(kind, Gst.Rank.MARGINAL)
        software = [f for f in every if "Hardware" not in (f.get_metadata("klass") or "")]
        caps = Gst.Caps.from_string("video/x-vp9")
        if not Gst.ElementFactory.list_filter(software, caps, Gst.PadDirection.SINK, False):
            self.skipTest("no software VP9 decoder")
        with mock.patch.object(Gst.ElementFactory, "list_get_elements", return_value=software):
            self.assertFalse(_has_hardware_decoder(caps))

    def test_missing_video_decoder_message(self):
        import player
        Gst = player.Gst
        for name, detail, expected in (
            ("missing-plugin", "type=decoder, detail=video/x-h265", True),
            ("missing-plugin", "type=decoder, detail=audio/mpeg", False),
            ("progress", "video/x-h265", False),
        ):
            msg = mock.Mock(type=Gst.MessageType.ELEMENT)
            msg.get_structure.return_value.get_name.return_value = name
            msg.get_structure.return_value.to_string.return_value = detail
            self.assertIs(player._is_missing_video_decoder(msg), expected)
        self.assertFalse(player._is_missing_video_decoder(mock.Mock(type=Gst.MessageType.EOS)))

    @mock.patch("player.log")
    def test_intro_error_retries_at_start_and_ignores_stale_events(self, _log):
        import player
        show = Show.__new__(Show)
        show.phase = Phase.INTRO
        show._intro_software = False
        show._intro_bus_watch_id = show._first_frame_handler = show._intro_pos_ns = 0
        show.intro_picture = mock.Mock()
        show.intro_bin = first = mock.Mock()
        first.query_position.return_value = (False, 0)
        show._build_intro_bin = mock.Mock(side_effect=lambda: mock.Mock())
        show._finish_intro_into_loop = finish = mock.Mock(return_value=False)
        with mock.patch.object(player.Gst.ElementFactory, "make"):
            show._recover_intro(first)
            second = show.intro_bin
            self.assertIsNot(second, first)
            show._on_intro_eos(first)  # EOS of the replaced pipeline
            finish.assert_not_called()
            second.query_position.return_value = (False, 0)
            show._recover_intro(second)  # software failed as well
            finish.assert_called_once_with()
            # Halfway through, do not start over even if the position query fails.
            show._intro_software, show._intro_pos_ns = False, 5 * player.Gst.SECOND
            show._recover_intro(second)
            self.assertIs(show.intro_bin, second)
            self.assertEqual(finish.call_count, 2)
            show.phase = Phase.ENDING
            show._recover_intro(second)
            self.assertEqual(finish.call_count, 2)

    def _failing_show(self):
        show = Show.__new__(Show)
        show.phase = Phase.REVEALED
        show.intro_gone = show._supports_loop_background = True
        show._loop_software = False
        show._loop_bus_watch_id = 7
        show._loop_is_playing = True
        show.loop_bin = mock.Mock()
        show.loop_picture = mock.Mock()
        show._build_loop_bin = mock.Mock(side_effect=lambda: mock.Mock())
        show._sync_loop_playback_state = mock.Mock()
        show.finish = mock.Mock()
        return show

    @mock.patch("player.log")
    def test_loop_error_retries_software_once_then_closes(self, _log):
        import player
        show = self._failing_show()
        first = show.loop_bin
        with mock.patch.object(player.Gst.ElementFactory, "make"):
            show._recover_loop(first)
            second = show.loop_bin
            self.assertIsNot(second, first)
            self.assertTrue(show._loop_software)
            show._recover_loop(first)  # late duplicate error from the old pipeline
            self.assertIs(show.loop_bin, second)
            show.finish.assert_not_called()
            show._recover_loop(second)
        self.assertIsNone(show.loop_bin)
        self.assertFalse(show._supports_loop_background)
        show._build_loop_bin.assert_called_once()
        show.finish.assert_called_once_with(fast=False)

    @mock.patch("player.log")
    def test_loop_failure_during_intro_waits_for_intro_end(self, _log):
        show = self._failing_show()
        show.phase, show.intro_gone, show._loop_software = Phase.INTRO, False, True
        show._recover_loop(show.loop_bin)
        show.finish.assert_not_called()
        self.assertFalse(show._supports_loop_background)

    def test_failed_state_change_schedules_recovery(self):
        import player
        pipeline, recover = mock.Mock(), mock.Mock()
        pipeline.set_state.return_value = player.Gst.StateChangeReturn.FAILURE
        with mock.patch("player.GLib.idle_add") as idle:
            Show._set_bin_state(pipeline, player.Gst.State.PLAYING, recover)
            idle.assert_called_once_with(recover, pipeline)

    def test_without_xshape_overlay_yields_to_covering_window(self):
        tracker = X11Tracker.__new__(X11Tracker)
        tracker.x11, tracker.xext, tracker.dpy, tracker.root = mock.MagicMock(), None, 1, 10
        tracker._atoms, tracker._above_state, tracker._restack_state = {}, {}, {}
        tracker._last_geom, tracker._last_shape, tracker._direct_xid = {}, {}, None
        tracker._overlay_xid = lambda _w: 100
        tracker._watch_target = mock.Mock()
        tracker._window_rect = mock.Mock(return_value=(0, 0, 800, 600, True))
        tracker._window_states = mock.Mock(return_value=set())
        tracker._get_prop_ulongs = mock.Mock(return_value=[200, 100, 300])
        tracker._send_wm_state, tracker._send_restack_window = mock.Mock(), mock.Mock()
        tw = TargetWindow("200", 123, 0, 0, 800, 600)
        tracker.sync_overlay(None, tw, True)
        tracker._send_wm_state.assert_called_with(100, tracker._NET_WM_STATE_ADD, "_NET_WM_STATE_ABOVE")
        tw.covered_by_other = True
        tracker.sync_overlay(None, tw, True)
        tracker._send_wm_state.assert_called_with(100, tracker._NET_WM_STATE_REMOVE, "_NET_WM_STATE_ABOVE")
        tracker._send_restack_window.assert_called_once_with(100, 200, tracker._STACK_ABOVE)

    def test_content_inset_cache_is_dropped_after_resize(self):
        tracker = X11Tracker.__new__(X11Tracker)
        tracker._content_insets, tracker._content_sizes = {}, {}
        tracker._watched_window = 0
        tracker.dpy = tracker.root = 1
        tracker.x11 = mock.Mock()
        size = [816, 620]

        def attributes(_dpy, _win, ref):
            ref._obj.width, ref._obj.height, ref._obj.map_state = size[0], size[1], 2
            return 1

        tracker.x11.XGetWindowAttributes.side_effect = attributes
        with mock.patch.object(tracker, "_opaque_content_rect", side_effect=[(8, 10, 800, 600), None, None]):
            self.assertEqual(tracker._window_rect(42)[:4], (8, 10, 800, 600))
            self.assertEqual(tracker._window_rect(42)[:4], (8, 10, 800, 600))
            size[:] = [500, 400]
            self.assertEqual(tracker._window_rect(42)[:4], (0, 0, 500, 400))
        self.assertEqual(tracker._content_insets, {})

    def test_drag_does_not_relayout_unchanged_video(self):
        show = Show.__new__(Show)
        show.tracker = mock.Mock(spec=X11Tracker)
        show.tracker.compositor_manages_geometry = False
        show.window = mock.Mock()
        show.window.get_scale_factor.return_value = 2
        show._last_layout = None
        show._attached = show._last_visible = True
        show.title_hint = None
        show.sub_view = show.video_frame = mock.Mock()
        for x in (10, 20, 30):
            show._apply_target_rect(TargetWindow("42", 123, x, 50, 1600, 900))
        show.window.set_default_size.assert_called_once_with(800, 450)
        self.assertEqual(show.tracker.sync_overlay.call_count, 3)

    def test_green_guard_skips_full_reads_for_normal_frames(self):
        from player import Gst, _GreenFrameGuard
        Gst.init(None)
        guard = _GreenFrameGuard()
        info = mock.Mock()
        normal = info.get_buffer.return_value
        normal.get_size.return_value = 1920 * 1080 * 4
        normal.extract_dup.return_value = bytes(4)
        self.assertEqual(guard.probe(None, info), Gst.PadProbeReturn.OK)
        normal.map.assert_not_called()
        for pixel, result in ((bytes([0, 73, 0, 255]), Gst.PadProbeReturn.DROP),
                              (bytes([0, 0, 0, 255]), Gst.PadProbeReturn.OK)):
            info.get_buffer.return_value = Gst.Buffer.new_wrapped(pixel * 4096)
            self.assertEqual(guard.probe(None, info), result)
        self.assertEqual(guard.dropped, 1)

    def test_x11_hidpi_intro_layout_and_input_shape(self):
        tracker = X11Tracker.__new__(X11Tracker)
        tracker.x11 = mock.Mock()
        tracker.xext = mock.Mock()
        tracker.dpy = 1
        tracker._overlay_xid = lambda _: 42
        show = Show.__new__(Show)
        show.tracker = tracker
        show.window = mock.Mock()
        target = TargetWindow("100", 123, 0, 0, 2826, 1822)
        for scale in (1, 2):
            show.window.get_scale_factor.return_value = scale
            self.assertEqual(show._layout_size(target), (2826 // scale, 1822 // scale))
        tracker.set_click_through(show.window, False)
        tracker.xext.XShapeCombineMask.assert_called_once_with(
            1, 42, tracker._SHAPE_INPUT, 0, 0, 0, tracker._SHAPE_SET
        )
        tracker.set_click_through(show.window, True)
        self.assertEqual(tracker.xext.XShapeCombineRectangles.call_args.args[6], 0)

    def test_x11_shell_layer_waits_for_ack_and_falls_back(self):
        tracker = X11Tracker.__new__(X11Tracker)
        tracker.x11 = mock.Mock()
        tracker.dpy = 1
        tracker._overlay_xid = lambda _: 42
        tracker._direct_xid = 42
        tracker._shell = mock.Mock()
        tracker._shell_changed()
        tracker._content_insets = {100: (8, 10, 800, 600)}
        tracker._watched_window = 100
        tracker._last_geom = {}
        tracker._apply_overlay_shape = mock.Mock()
        target = TargetWindow("100", 123, 10, 20, 800, 600)
        tracker._pass_through = False
        tracker.sync_overlay(None, target, True)
        tracker._shell.call.assert_not_called()
        tracker._pass_through = True
        tracker.sync_overlay(None, target, True)
        request = tracker._shell_request
        self.assertEqual(request, (42, 100, 123, 8, 10, 800, 600))
        self.assertEqual(tracker._last_geom[42], (10, 20, 800, 600))
        tracker._shell.call_finish.return_value.unpack.return_value = (True,)
        tracker._layer_ready(tracker._shell, None, request)
        # Keep one pixel in the root so GTK continues painting after a drag.
        x, y, w, h = tracker._last_geom[42]
        self.assertEqual((x + w, y + h), (1, 1))
        tracker.x11.reset_mock()
        for target.x in range(100):
            tracker.sync_overlay(None, target, True)
        tracker.x11.XMoveResizeWindow.assert_not_called()
        tracker._shell.call.assert_called_once()
        tracker._shell_changed()
        tracker._shell.get_name_owner.return_value = None
        tracker.sync_overlay(None, target, True)
        tracker.x11.XMoveResizeWindow.assert_called_once_with(1, 42, 99, 20, 800, 600)
        tracker._layer_ready(tracker._shell, None, request)
        self.assertIsNone(tracker._shell_layer)

    def test_x11_move_batch_uses_latest_root_position(self):
        import ctypes
        from window_tracker import _XConfigureEvent

        tracker = X11Tracker.__new__(X11Tracker)
        tracker.x11 = mock.Mock()
        tracker._event_dpy = 2
        tracker._watched_window = 42
        tracker._event_buffer = (ctypes.c_long * 24)()
        tracker._content_insets = {42: (8, 10, 800, 600)}
        tracker._watched_size = (816, 620)
        tracker._window_rect = mock.Mock(return_value=(1, 2, 3, 4, True))
        target = TargetWindow("42", 123, 0, 0, 800, 600)
        positions = []
        tracker._geom_watchers = [lambda: positions.append(tracker.target_geometry(target))]
        events = [_XConfigureEvent(type=22, window=42, send_event=1, x=x, y=50,
                                  width=816, height=620) for x in (10, 60, -40)]

        def pop_event(display, dest):
            self.assertEqual(display, tracker._event_dpy)
            event = events.pop(0)
            ctypes.memmove(dest, ctypes.byref(event), ctypes.sizeof(event))

        tracker.x11.XPending.side_effect = lambda _: len(events)
        tracker.x11.XNextEvent.side_effect = pop_event
        tracker._on_x_readable(None, None)
        self.assertEqual(positions, [(-32, 60, 800, 600)])
        tracker._window_rect.assert_not_called()
        tracker._parent_is_root = True
        events.append(_XConfigureEvent(type=22, window=42, x=110, y=75, width=816, height=620))
        tracker._on_x_readable(None, None)
        self.assertEqual(positions[-1], (118, 85, 800, 600))
        tracker._window_rect.assert_not_called()
        events.extend([_XConfigureEvent(type=21, window=42),
                       _XConfigureEvent(type=22, window=42, width=816, height=620)])
        tracker._on_x_readable(None, None)
        self.assertEqual(positions[-1], (1, 2, 3, 4))
        events.append(_XConfigureEvent(type=22, window=42, send_event=1, width=900, height=620))
        tracker._on_x_readable(None, None)
        self.assertEqual(positions[-1], (1, 2, 3, 4))
        self.assertEqual(tracker.target_geometry(target), (1, 2, 3, 4))

    @mock.patch("player.GLib.source_remove")
    @mock.patch("player.GLib.timeout_add", side_effect=[11, 12])
    def test_x11_drag_keeps_last_frame_until_settled(self, timer, remove):
        show = Show.__new__(Show)
        show.phase = Phase.REVEALED
        show.target = TargetWindow("42", 123, 10, 20, 800, 600)
        show.tracker = mock.Mock(spec=X11Tracker)
        show.tracker.compositor_manages_geometry = False
        show.tracker.compositor_manages_visibility = None
        show.tracker.find_target.return_value = TargetWindow("42", 123, 90, 20, 800, 600)
        show.title_hint = None
        show.window = mock.Mock()
        show._attached = show._last_visible = show.intro_gone = True
        show._sleeping = show._fully_covered = show._drag_quiet = show.paused = False
        show._drag_quiet_timer_id = show._alpha_timer_id = 0
        show.intro_picture = None
        show._loop_is_playing = True
        show.loop_bin = mock.Mock()
        show._apply_target_rect = mock.Mock()
        show._reapply_input_region = mock.Mock()
        show._update_follow_interval = mock.Mock(return_value=False)
        show.tracker.target_geometry.return_value = (10, 20, 800, 600)
        show._on_target_configure()  # restacking alone must not hide the overlay
        show.window.set_visible.assert_not_called()
        show.tracker.target_geometry.return_value = (50, 20, 800, 600)
        show._on_target_configure()
        show.tracker.target_geometry.return_value = (90, 20, 800, 600)
        show._on_target_configure()
        show.window.set_visible.assert_not_called()
        self.assertEqual(show.tracker.move_overlay.call_count, 2)
        show.tracker.move_overlay.assert_called_with(show.window, (90, 20, 800, 600), [])
        show._apply_target_rect.assert_not_called()
        self.assertFalse(show._loop_is_playing)
        remove.assert_called_once_with(11)
        show._end_drag_quiet()
        show.window.set_visible.assert_not_called()
        show._apply_target_rect.assert_called_with(show.tracker.find_target.return_value)
        self.assertTrue(show._loop_is_playing)

        # Polling also detects a missed move and must still honor occlusion.
        timer.side_effect = [13]
        show.tracker.find_target.return_value = TargetWindow("42", 123, 120, 20, 800, 600)
        show._follow_tick()
        self.assertTrue(show._drag_quiet)
        show.tracker.find_target.return_value.fully_covered = True
        show._end_drag_quiet()
        show.window.set_visible.assert_called_with(False)
        self.assertFalse(show._loop_is_playing)

    def test_show_power_saving_and_fallback_behavior(self) -> None:
        if not (os.environ.get("DISPLAY") or os.environ.get("WAYLAND_DISPLAY")):
            self.skipTest("no display server")
        ffmpeg_exe = find_ffmpeg()
        if not ffmpeg_exe:
            self.skipTest("ffmpeg unavailable")

        import gi
        gi.require_version("Gtk", "4.0")
        from gi.repository import GLib, Gtk

        class DummyTracker(BaseTracker):
            name = "Dummy"
            compositor_manages_geometry = True

            def __init__(self, target: TargetWindow) -> None:
                self.current: TargetWindow | None = target

            def find_target(self, target_pid=None, title_hint=None):
                return self.current

        with tempfile.TemporaryDirectory() as tmp:
            intro_webm = Path(tmp) / "intro.webm"
            loop_webm = Path(tmp) / "loop.webm"
            subprocess.run(
                [
                    ffmpeg_exe, "-y", "-v", "error",
                    "-f", "lavfi", "-i", "color=c=black:s=64x64:d=0.4",
                    "-f", "lavfi", "-i", "anullsrc=r=44100:cl=mono",
                    "-t", "0.4", "-c:v", "libvpx-vp9", "-c:a", "libopus", str(intro_webm),
                ],
                check=True,
            )
            subprocess.run(
                [
                    ffmpeg_exe, "-y", "-v", "error",
                    "-f", "lavfi", "-i", "color=c=black:s=64x64:d=0.4",
                    "-c:v", "libvpx-vp9", "-an", str(loop_webm),
                ],
                check=True,
            )
            media = ResolvedMedia(intro_path=intro_webm, loop_path=loop_webm, transcoded=True)
            cfg = Config()

            app = Gtk.Application(application_id="io.github.wynneceles.TestPowerShow", flags=0)
            results: dict = {}

            def on_act(a: Gtk.Application) -> None:
                t1 = TargetWindow(window_id="1", pid=8888, x=100, y=100, width=400, height=300)
                tracker = DummyTracker(t1)
                show = Show(
                    app=a,
                    tracker=tracker,
                    media=media,
                    target=t1,
                    config=cfg,
                    with_intro=False,
                    on_done=lambda _s: None,
                )
                results["playing_initial"] = show._loop_is_playing

                # Simulate fully covered -> loop_bin pauses and poll slows to 250ms
                tracker.current = TargetWindow(
                    window_id="1", pid=8888, x=100, y=100, width=400, height=300, fully_covered=True
                )
                show._follow_tick()
                results["playing_covered"] = show._loop_is_playing
                results["interval_covered"] = show._follow_interval_ms

                # Simulate restored -> loop_bin resumes and poll restores to 200ms
                tracker.current = TargetWindow(
                    window_id="1", pid=8888, x=100, y=100, width=400, height=300, fully_covered=False
                )
                show._follow_tick()
                results["playing_uncovered"] = show._loop_is_playing
                results["interval_uncovered"] = show._follow_interval_ms

                # Simulate minimized (None) -> hidden & paused, but compositor-managed window stays mapped
                tracker.current = None
                show._follow_tick()
                results["visible_minimized"] = show._last_visible
                results["window_still_mapped"] = show.window.get_visible()
                results["playing_minimized"] = show._loop_is_playing
                show.teardown()

                # FallbackTracker Show: click-through during intro, no skip button, reveal fades out
                fb = FallbackTracker("fallback")
                fb_t = TargetWindow(window_id="fallback", pid=8888, x=50, y=50, width=640, height=360, maximized=False)
                show_fb = Show(
                    app=a,
                    tracker=fb,
                    media=media,
                    target=fb_t,
                    config=cfg,
                    with_intro=True,
                    on_done=lambda _s: None,
                )
                results["fb_click_through"] = show_fb._click_through
                results["fb_skip_visible"] = show_fb.skip_button.get_visible()
                show_fb.reveal(quick=False)
                results["fb_phase_after_reveal"] = show_fb.phase
                show_fb.teardown()

                # KWin-style tracker (compositor_manages_geometry=True, compositor_manages_visibility=False)
                # must still hide/restore GTK window when minimized/unminimized
                class KWinDummyTracker(BaseTracker):
                    name = "KWinDummy"
                    compositor_manages_geometry = True
                    compositor_manages_visibility = False

                    def __init__(self, target: TargetWindow) -> None:
                        self.current: TargetWindow | None = target

                    def find_target(self, target_pid=None, title_hint=None):
                        return self.current

                self.assertFalse(KWinWaylandTracker.compositor_manages_visibility)
                kwin_tracker = KWinDummyTracker(t1)
                show_kwin = Show(
                    app=a,
                    tracker=kwin_tracker,
                    media=media,
                    target=t1,
                    config=cfg,
                    with_intro=True,
                    on_done=lambda _s: None,
                )
                results["kwin_initial_visible"] = show_kwin.window.get_visible()
                kwin_tracker.current = None
                show_kwin._follow_tick()
                results["kwin_minimized_visible"] = show_kwin.window.get_visible()
                kwin_tracker.current = t1
                show_kwin._follow_tick()
                results["kwin_restored_visible"] = show_kwin.window.get_visible()
                show_kwin.teardown()
                a.quit()

            app.connect("activate", on_act)
            app.run(None)
            self.assertTrue(results["playing_initial"])
            self.assertFalse(results["playing_covered"])
            self.assertEqual(results["interval_covered"], 250)
            self.assertTrue(results["playing_uncovered"])
            self.assertEqual(results["interval_uncovered"], 200)
            self.assertFalse(results["visible_minimized"])
            self.assertTrue(results["window_still_mapped"])
            self.assertFalse(results["playing_minimized"])
            self.assertTrue(results["fb_click_through"])
            self.assertFalse(results["fb_skip_visible"])
            self.assertEqual(results["fb_phase_after_reveal"], Phase.ENDING)
            self.assertTrue(results["kwin_initial_visible"])
            self.assertFalse(results["kwin_minimized_visible"])
            self.assertTrue(results["kwin_restored_visible"])


if __name__ == "__main__":
    unittest.main()
