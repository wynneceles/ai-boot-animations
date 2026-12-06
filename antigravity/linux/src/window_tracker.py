# Copyright (C) 2026 wynneceles
# This program is free software under the GNU General Public License v3.

from __future__ import annotations

import ctypes
import ctypes.util
import json
import os
import socket
import subprocess
import tempfile
import time
from dataclasses import dataclass
from pathlib import Path
from typing import Callable

import gi

gi.require_version("Gio", "2.0")
gi.require_version("GLib", "2.0")
from gi.repository import Gio, GLib  # noqa: E402

from logger import log  # noqa: E402

GNOME_EXT_UUID = "antigravity-boot-animation@wynneceles.github.io"
GNOME_DBUS_NAME = "io.github.wynneceles.AntigravityBootAnimation.GnomeHelper"
GNOME_DBUS_PATH = "/io/github/wynneceles/AntigravityBootAnimation/GnomeHelper"
KWIN_DBUS_NAME = "io.github.wynneceles.AntigravityBootAnimation.KWinBridge"
KWIN_DBUS_PATH = "/io/github/wynneceles/AntigravityBootAnimation/KWinBridge"
OVERLAY_TITLE = "AntigravityBootAnimationOverlay"


@dataclass
class TargetWindow:
    window_id: str
    pid: int
    x: int
    y: int
    width: int
    height: int
    maximized: bool = False
    visible: bool = True
    covered_by_other: bool = False
    fully_covered: bool = False


def is_wayland_session() -> bool:
    return bool(os.environ.get("WAYLAND_DISPLAY")) or os.environ.get("XDG_SESSION_TYPE", "").lower() == "wayland"


def desktop_environment() -> str:
    return (os.environ.get("XDG_CURRENT_DESKTOP") or os.environ.get("DESKTOP_SESSION") or "").lower()


def _read_proc_cmdline(pid: int) -> list[str]:
    try:
        raw = Path(f"/proc/{pid}/cmdline").read_bytes()
    except OSError:
        return []
    if not raw:
        return []
    return [part.decode("utf-8", "replace") for part in raw.split(b"\x00") if part]


def _read_proc_exe(pid: int) -> str:
    try:
        return os.readlink(f"/proc/{pid}/exe")
    except OSError:
        return ""


def _read_proc_comm(pid: int) -> str:
    try:
        return Path(f"/proc/{pid}/comm").read_text(encoding="utf-8", errors="replace").strip()
    except OSError:
        return ""


def is_antigravity_main_process(pid: int, own_pid: int | None = None) -> bool:
    if own_pid is None:
        own_pid = os.getpid()
    if pid <= 1 or pid == own_pid:
        return False
    exe_base = os.path.basename(_read_proc_exe(pid)).lower()
    if exe_base:
        if exe_base != "antigravity" and not exe_base.startswith("electron"):
            return False
    else:
        comm = _read_proc_comm(pid).lower()
        if comm and comm != "antigravity" and not comm.startswith("electron"):
            return False

    argv = _read_proc_cmdline(pid)
    if not argv:
        return False
    # Chromium/Electron zygote & helper processes rewrite argv[0] as one space-separated string.
    full_cmd = " ".join(argv)
    tokens = full_cmd.split()
    arg0_base = os.path.basename(tokens[0]).lower() if tokens else ""

    # Must actually be the antigravity binary (not bash/python/language_server mentioning antigravity in args).
    if exe_base:
        if exe_base != "antigravity" and not (exe_base.startswith("electron") and arg0_base == "antigravity"):
            return False
    else:
        comm = _read_proc_comm(pid).lower()
        if arg0_base != "antigravity" and comm != "antigravity":
            return False

    for token in tokens[1:]:
        if token.startswith("--type=") or token.startswith("--import=") or token.startswith("--utility-sub-type="):
            return False
    return True


def find_antigravity_pids() -> list[int]:
    own = os.getpid()
    pids: list[int] = []
    try:
        entries = os.listdir("/proc")
    except OSError:
        return pids
    for entry in entries:
        if not entry.isdigit():
            continue
        pid = int(entry)
        if is_antigravity_main_process(pid, own_pid=own):
            pids.append(pid)
    pids.sort()
    return pids


class ProcessWatcher:
    """Polls /proc to detect Antigravity launches and exits without polling X11/D-Bus needlessly."""

    def __init__(self, ignore_existing: bool = True) -> None:
        self.seen_pids: set[int] = set(find_antigravity_pids()) if ignore_existing else set()
        self.active_pids: set[int] = set(find_antigravity_pids())

    def poll(self) -> tuple[list[int], bool]:
        current = set(find_antigravity_pids())
        launched = sorted(pid for pid in current if pid not in self.seen_pids)
        self.seen_pids.update(launched)
        was_running = bool(self.active_pids)
        self.active_pids = current
        all_exited = was_running and not current
        return launched, all_exited

    def mark_seen(self, pid: int) -> None:
        if pid > 0:
            self.seen_pids.add(pid)


# ───────────────────────────────── Base Tracker ─────────────────────────────────

class BaseTracker:
    name = "base"
    status_note = ""
    compositor_manages_geometry = False
    compositor_manages_visibility: bool | None = None
    can_track_windows = True
    supports_loop_background = True

    def find_target(self, target_pid: int | None = None, title_hint: str | None = None) -> TargetWindow | None:
        return None

    def attach_overlay(self, gtk_window, target: TargetWindow, title_hint: str | None = None) -> None:
        pass

    def sync_overlay(self, gtk_window, target: TargetWindow, visible: bool, title_hint: str | None = None) -> None:
        pass

    def set_click_through(self, gtk_window, enabled: bool) -> None:
        pass

    def detach_overlay(self, gtk_window) -> None:
        pass

    def close(self) -> None:
        pass


# ───────────────────────────────── X11 Backend ─────────────────────────────────

class _XWindowAttributes(ctypes.Structure):
    _fields_ = [
        ("x", ctypes.c_int),
        ("y", ctypes.c_int),
        ("width", ctypes.c_int),
        ("height", ctypes.c_int),
        ("border_width", ctypes.c_int),
        ("depth", ctypes.c_int),
        ("visual", ctypes.c_void_p),
        ("root", ctypes.c_ulong),
        ("c_class", ctypes.c_int),
        ("bit_gravity", ctypes.c_int),
        ("win_gravity", ctypes.c_int),
        ("backing_store", ctypes.c_int),
        ("backing_planes", ctypes.c_ulong),
        ("backing_pixel", ctypes.c_ulong),
        ("save_under", ctypes.c_int),
        ("colormap", ctypes.c_ulong),
        ("map_installed", ctypes.c_int),
        ("map_state", ctypes.c_int),
        ("all_event_masks", ctypes.c_long),
        ("your_event_mask", ctypes.c_long),
        ("do_not_propagate_mask", ctypes.c_long),
        ("override_redirect", ctypes.c_int),
        ("screen", ctypes.c_void_p),
    ]


class _XRectangle(ctypes.Structure):
    _fields_ = [
        ("x", ctypes.c_short),
        ("y", ctypes.c_short),
        ("width", ctypes.c_ushort),
        ("height", ctypes.c_ushort),
    ]


class _XErrorEvent(ctypes.Structure):
    _fields_ = [
        ("type", ctypes.c_int),
        ("display", ctypes.c_void_p),
        ("resourceid", ctypes.c_ulong),
        ("serial", ctypes.c_ulong),
        ("error_code", ctypes.c_ubyte),
        ("request_code", ctypes.c_ubyte),
        ("minor_code", ctypes.c_ubyte),
    ]


_X_ERROR_HANDLER_TYPE = ctypes.CFUNCTYPE(ctypes.c_int, ctypes.c_void_p, ctypes.POINTER(_XErrorEvent))
_X11_ACTIVE_DISPLAYS: set[int] = set()
_X11_INSTALLED_CB = None
_X11_PREV_HANDLER_FN = None


def _install_x11_error_handler(lib_x11) -> None:
    global _X11_INSTALLED_CB, _X11_PREV_HANDLER_FN
    if _X11_INSTALLED_CB is not None:
        return
    lib_x11.XSetErrorHandler.argtypes = [_X_ERROR_HANDLER_TYPE]
    lib_x11.XSetErrorHandler.restype = ctypes.c_void_p

    def _on_x_error(dpy_ptr, ev_ptr):
        ev = ev_ptr.contents
        # BadWindow (3) and BadMatch (8) happen asynchronously on reparenting WMs or closing windows.
        if ev.error_code in (3, 8) or int(dpy_ptr or 0) in _X11_ACTIVE_DISPLAYS:
            return 0
        if _X11_PREV_HANDLER_FN is not None:
            return _X11_PREV_HANDLER_FN(dpy_ptr, ev_ptr)
        return 0

    _X11_INSTALLED_CB = _X_ERROR_HANDLER_TYPE(_on_x_error)
    prev_ptr = lib_x11.XSetErrorHandler(_X11_INSTALLED_CB)
    if prev_ptr:
        _X11_PREV_HANDLER_FN = ctypes.cast(prev_ptr, _X_ERROR_HANDLER_TYPE)


class _XClientMessageData(ctypes.Union):
    _fields_ = [("b", ctypes.c_char * 20), ("s", ctypes.c_short * 10), ("l", ctypes.c_long * 5)]


class _XClientMessageEvent(ctypes.Structure):
    _fields_ = [
        ("type", ctypes.c_int),
        ("serial", ctypes.c_ulong),
        ("send_event", ctypes.c_int),
        ("display", ctypes.c_void_p),
        ("window", ctypes.c_ulong),
        ("message_type", ctypes.c_ulong),
        ("format", ctypes.c_int),
        ("data", _XClientMessageData),
    ]


class X11Tracker(BaseTracker):
    name = "X11"
    status_note = "X11 原生窗口追踪"

    _IS_VIEWABLE = 2
    _STACK_ABOVE = 0
    _SHAPE_SET = 0
    _SHAPE_INPUT = 2
    _NET_WM_STATE_REMOVE = 0
    _NET_WM_STATE_ADD = 1

    def __init__(self) -> None:
        lib_x11 = ctypes.util.find_library("X11")
        lib_xext = ctypes.util.find_library("Xext")
        if not lib_x11:
            raise RuntimeError("libX11 不可用")
        self.x11 = ctypes.CDLL(lib_x11)
        self.xext = ctypes.CDLL(lib_xext) if lib_xext else None

        self.x11.XOpenDisplay.argtypes = [ctypes.c_char_p]
        self.x11.XOpenDisplay.restype = ctypes.c_void_p
        self.x11.XCloseDisplay.argtypes = [ctypes.c_void_p]
        self.x11.XDefaultRootWindow.argtypes = [ctypes.c_void_p]
        self.x11.XDefaultRootWindow.restype = ctypes.c_ulong
        self.x11.XInternAtom.argtypes = [ctypes.c_void_p, ctypes.c_char_p, ctypes.c_int]
        self.x11.XInternAtom.restype = ctypes.c_ulong
        self.x11.XGetWindowProperty.argtypes = [
            ctypes.c_void_p,
            ctypes.c_ulong,
            ctypes.c_ulong,
            ctypes.c_long,
            ctypes.c_long,
            ctypes.c_int,
            ctypes.c_ulong,
            ctypes.POINTER(ctypes.c_ulong),
            ctypes.POINTER(ctypes.c_int),
            ctypes.POINTER(ctypes.c_ulong),
            ctypes.POINTER(ctypes.c_ulong),
            ctypes.POINTER(ctypes.c_void_p),
        ]
        self.x11.XGetWindowProperty.restype = ctypes.c_int
        self.x11.XFree.argtypes = [ctypes.c_void_p]
        self.x11.XGetWindowAttributes.argtypes = [ctypes.c_void_p, ctypes.c_ulong, ctypes.POINTER(_XWindowAttributes)]
        self.x11.XGetWindowAttributes.restype = ctypes.c_int
        self.x11.XTranslateCoordinates.argtypes = [
            ctypes.c_void_p,
            ctypes.c_ulong,
            ctypes.c_ulong,
            ctypes.c_int,
            ctypes.c_int,
            ctypes.POINTER(ctypes.c_int),
            ctypes.POINTER(ctypes.c_int),
            ctypes.POINTER(ctypes.c_ulong),
        ]
        self.x11.XTranslateCoordinates.restype = ctypes.c_int
        self.x11.XMoveResizeWindow.argtypes = [
            ctypes.c_void_p,
            ctypes.c_ulong,
            ctypes.c_int,
            ctypes.c_int,
            ctypes.c_uint,
            ctypes.c_uint,
        ]
        self.x11.XSendEvent.argtypes = [
            ctypes.c_void_p,
            ctypes.c_ulong,
            ctypes.c_int,
            ctypes.c_long,
            ctypes.c_void_p,
        ]
        self.x11.XFlush.argtypes = [ctypes.c_void_p]
        self.x11.XSync.argtypes = [ctypes.c_void_p, ctypes.c_int]

        if self.xext:
            self.xext.XShapeCombineRectangles.argtypes = [
                ctypes.c_void_p,
                ctypes.c_ulong,
                ctypes.c_int,
                ctypes.c_int,
                ctypes.c_int,
                ctypes.POINTER(_XRectangle),
                ctypes.c_int,
                ctypes.c_int,
                ctypes.c_int,
            ]

        _install_x11_error_handler(self.x11)

        self.dpy = self.x11.XOpenDisplay(None)
        if not self.dpy:
            raise RuntimeError("XOpenDisplay 失败")
        _X11_ACTIVE_DISPLAYS.add(int(self.dpy))
        self.root = self.x11.XDefaultRootWindow(self.dpy)
        self._atoms: dict[str, int] = {}
        self._above_state: dict[int, bool] = {}
        self._last_geom: dict[int, tuple[int, int, int, int]] = {}
        self._restack_state: dict[int, tuple[int, float]] = {}

    def _atom(self, name: str) -> int:
        if name not in self._atoms:
            self._atoms[name] = int(self.x11.XInternAtom(self.dpy, name.encode("ascii"), 0))
        return self._atoms[name]

    def _get_prop_ulongs(self, win: int, prop_name: str) -> list[int]:
        atom = self._atom(prop_name)
        actual_type = ctypes.c_ulong()
        actual_format = ctypes.c_int()
        nitems = ctypes.c_ulong()
        bytes_after = ctypes.c_ulong()
        data = ctypes.c_void_p()
        rc = self.x11.XGetWindowProperty(
            self.dpy,
            win,
            atom,
            0,
            4096,
            0,
            0,  # AnyPropertyType
            ctypes.byref(actual_type),
            ctypes.byref(actual_format),
            ctypes.byref(nitems),
            ctypes.byref(bytes_after),
            ctypes.byref(data),
        )
        if rc != 0 or not data.value:
            return []
        try:
            count = nitems.value
            if actual_format.value == 32:
                arr = ctypes.cast(data.value, ctypes.POINTER(ctypes.c_ulong))
                return [int(arr[i]) for i in range(count)]
            return []
        finally:
            self.x11.XFree(data)

    def _get_prop_str(self, win: int, prop_name: str) -> str:
        atom = self._atom(prop_name)
        actual_type = ctypes.c_ulong()
        actual_format = ctypes.c_int()
        nitems = ctypes.c_ulong()
        bytes_after = ctypes.c_ulong()
        data = ctypes.c_void_p()
        rc = self.x11.XGetWindowProperty(
            self.dpy,
            win,
            atom,
            0,
            4096,
            0,
            0,
            ctypes.byref(actual_type),
            ctypes.byref(actual_format),
            ctypes.byref(nitems),
            ctypes.byref(bytes_after),
            ctypes.byref(data),
        )
        if rc != 0 or not data.value:
            return ""
        try:
            raw = ctypes.string_at(data.value, nitems.value)
            return raw.replace(b"\x00", b" ").decode("utf-8", "replace").strip()
        finally:
            self.x11.XFree(data)

    def _window_rect(self, win: int) -> tuple[int, int, int, int, bool] | None:
        attrs = _XWindowAttributes()
        if not self.x11.XGetWindowAttributes(self.dpy, win, ctypes.byref(attrs)):
            return None
        if attrs.map_state != self._IS_VIEWABLE or attrs.width <= 0 or attrs.height <= 0:
            return None
        rx = ctypes.c_int()
        ry = ctypes.c_int()
        child = ctypes.c_ulong()
        if not self.x11.XTranslateCoordinates(
            self.dpy, win, self.root, 0, 0, ctypes.byref(rx), ctypes.byref(ry), ctypes.byref(child)
        ):
            return None
        return (int(rx.value), int(ry.value), int(attrs.width), int(attrs.height), True)

    def _window_title(self, win: int) -> str:
        return self._get_prop_str(win, "_NET_WM_NAME") or self._get_prop_str(win, "WM_NAME")

    def _window_states(self, win: int) -> set[int]:
        return set(self._get_prop_ulongs(win, "_NET_WM_STATE"))

    def _overlay_xid(self, gtk_window) -> int | None:
        if gtk_window is None:
            return None
        surface = gtk_window.get_surface()
        if surface is None:
            return None
        try:
            return int(surface.get_xid())
        except Exception:
            return None

    def _send_wm_state(self, win: int, action: int, state_atom_name: str, second_atom_name: str | None = None) -> None:
        ev = _XClientMessageEvent()
        ev.type = 33  # ClientMessage
        ev.window = win
        ev.message_type = self._atom("_NET_WM_STATE")
        ev.format = 32
        ev.data.l[0] = action
        ev.data.l[1] = self._atom(state_atom_name)
        ev.data.l[2] = self._atom(second_atom_name) if second_atom_name else 0
        ev.data.l[3] = 1  # normal application
        self.x11.XSendEvent(self.dpy, self.root, 0, (1 << 20) | (1 << 19), ctypes.byref(ev))

    def _send_restack_window(self, win: int, sibling: int, detail: int = _STACK_ABOVE) -> None:
        ev = _XClientMessageEvent()
        ev.type = 33  # ClientMessage
        ev.window = win
        ev.message_type = self._atom("_NET_RESTACK_WINDOW")
        ev.format = 32
        ev.data.l[0] = 2  # pager/utility request source indication
        ev.data.l[1] = sibling
        ev.data.l[2] = detail
        ev.data.l[3] = 0
        ev.data.l[4] = 0
        self.x11.XSendEvent(self.dpy, self.root, 0, (1 << 20) | (1 << 19), ctypes.byref(ev))

    def find_target(self, target_pid: int | None = None, title_hint: str | None = None) -> TargetWindow | None:
        stack = self._get_prop_ulongs(self.root, "_NET_CLIENT_LIST_STACKING")
        if not stack:
            stack = self._get_prop_ulongs(self.root, "_NET_CLIENT_LIST")
        if not stack:
            return None

        cur_desktop_vals = self._get_prop_ulongs(self.root, "_NET_CURRENT_DESKTOP")
        cur_desktop = cur_desktop_vals[0] if cur_desktop_vals else None
        hidden_atom = self._atom("_NET_WM_STATE_HIDDEN")
        max_v = self._atom("_NET_WM_STATE_MAXIMIZED_VERT")
        max_h = self._atom("_NET_WM_STATE_MAXIMIZED_HORZ")
        fs_atom = self._atom("_NET_WM_STATE_FULLSCREEN")
        own_pid = os.getpid()

        best: tuple[int, TargetWindow, int] | None = None
        for idx, wid in enumerate(stack):
            title = self._window_title(wid)
            if title == OVERLAY_TITLE:
                continue
            pids = self._get_prop_ulongs(wid, "_NET_WM_PID")
            wpid = pids[0] if pids else 0
            if wpid == own_pid:
                continue
            states = self._window_states(wid)
            if hidden_atom in states:
                continue
            if cur_desktop is not None:
                desk_vals = self._get_prop_ulongs(wid, "_NET_WM_DESKTOP")
                if desk_vals and desk_vals[0] not in (cur_desktop, 0xFFFFFFFF):
                    continue

            if title_hint:
                if title_hint.lower() not in title.lower():
                    continue
            else:
                if target_pid is not None:
                    if wpid != target_pid:
                        continue
                else:
                    wm_class = self._get_prop_str(wid, "WM_CLASS").lower()
                    if "antigravity" not in wm_class and not is_antigravity_main_process(wpid, own_pid=own_pid):
                        continue

            rect = self._window_rect(wid)
            if not rect:
                continue
            x, y, w, h, _ = rect
            if w < 300 or h < 200:
                continue
            area = w * h
            maximized = (max_v in states and max_h in states) or (fs_atom in states)
            tw = TargetWindow(
                window_id=str(wid),
                pid=wpid,
                x=x,
                y=y,
                width=w,
                height=h,
                maximized=maximized,
                visible=True,
            )
            if best is None or area > best[0]:
                best = (area, tw, idx)

        if best is None:
            return None

        _, tw, target_idx = best
        covered = False
        fully_covered = False
        tx1, ty1, tx2, ty2 = tw.x, tw.y, tw.x + tw.width, tw.y + tw.height
        for wid in stack[target_idx + 1 :]:
            if self._window_title(wid) == OVERLAY_TITLE:
                continue
            pids = self._get_prop_ulongs(wid, "_NET_WM_PID")
            wpid = pids[0] if pids else 0
            if wpid == own_pid or (tw.pid and wpid == tw.pid):
                continue
            states = self._window_states(wid)
            if hidden_atom in states:
                continue
            rect = self._window_rect(wid)
            if not rect:
                continue
            ox, oy, ow, oh, _ = rect
            if ox < tx2 and (ox + ow) > tx1 and oy < ty2 and (oy + oh) > ty1:
                covered = True
                if ox <= tx1 and oy <= ty1 and (ox + ow) >= tx2 and (oy + oh) >= ty2:
                    fully_covered = True
        tw.covered_by_other = covered
        tw.fully_covered = fully_covered
        return tw

    def attach_overlay(self, gtk_window, target: TargetWindow, title_hint: str | None = None) -> None:
        xid = self._overlay_xid(gtk_window)
        if not xid:
            return
        self._above_state.pop(xid, None)
        self._last_geom.pop(xid, None)
        self._restack_state.pop(xid, None)
        self._send_wm_state(xid, self._NET_WM_STATE_ADD, "_NET_WM_STATE_SKIP_TASKBAR", "_NET_WM_STATE_SKIP_PAGER")
        self.sync_overlay(gtk_window, target, True, title_hint=title_hint)

    def sync_overlay(self, gtk_window, target: TargetWindow, visible: bool, title_hint: str | None = None) -> None:
        xid = self._overlay_xid(gtk_window)
        if not xid:
            return
        if not visible:
            self._above_state.pop(xid, None)
            self._last_geom.pop(xid, None)
            self._restack_state.pop(xid, None)
            return
        sent = False
        geom = (target.x, target.y, max(1, target.width), max(1, target.height))
        if self._last_geom.get(xid) != geom:
            self.x11.XMoveResizeWindow(self.dpy, xid, geom[0], geom[1], geom[2], geom[3])
            self._last_geom[xid] = geom
            sent = True
        want_above = not target.covered_by_other
        if self._above_state.get(xid) != want_above:
            self._send_wm_state(
                xid,
                self._NET_WM_STATE_ADD if want_above else self._NET_WM_STATE_REMOVE,
                "_NET_WM_STATE_ABOVE",
            )
            self._above_state[xid] = want_above
            sent = True
        if not want_above and not target.fully_covered:
            try:
                target_xid = int(target.window_id)
            except (TypeError, ValueError):
                target_xid = 0
            if target_xid > 0:
                now = time.monotonic()
                prev = self._restack_state.get(xid)
                need_restack = prev is None or prev[0] != target_xid
                if not need_restack and (now - prev[1]) >= 0.5:
                    stack = self._get_prop_ulongs(self.root, "_NET_CLIENT_LIST_STACKING")
                    if xid in stack and target_xid in stack and stack.index(xid) < stack.index(target_xid):
                        need_restack = True
                    else:
                        self._restack_state[xid] = (target_xid, now)
                if need_restack:
                    self._send_restack_window(xid, target_xid, self._STACK_ABOVE)
                    self._restack_state[xid] = (target_xid, now)
                    sent = True
        else:
            self._restack_state.pop(xid, None)
        if sent:
            self.x11.XFlush(self.dpy)

    def detach_overlay(self, gtk_window) -> None:
        xid = self._overlay_xid(gtk_window)
        if xid:
            self._above_state.pop(xid, None)
            self._last_geom.pop(xid, None)
            self._restack_state.pop(xid, None)

    def set_click_through(self, gtk_window, enabled: bool) -> None:
        xid = self._overlay_xid(gtk_window)
        if not xid or not self.xext:
            return
        if enabled:
            rect = _XRectangle(0, 0, 0, 0)
            self.xext.XShapeCombineRectangles(
                self.dpy, xid, self._SHAPE_INPUT, 0, 0, ctypes.byref(rect), 0, self._SHAPE_SET, 0
            )
        else:
            w = max(1, gtk_window.get_width() or 1920)
            h = max(1, gtk_window.get_height() or 1080)
            rect = _XRectangle(0, 0, w, h)
            self.xext.XShapeCombineRectangles(
                self.dpy, xid, self._SHAPE_INPUT, 0, 0, ctypes.byref(rect), 1, self._SHAPE_SET, 0
            )
        self.x11.XFlush(self.dpy)

    def close(self) -> None:
        if getattr(self, "dpy", None):
            _X11_ACTIVE_DISPLAYS.discard(int(self.dpy))
            self.x11.XCloseDisplay(self.dpy)
            self.dpy = None


# ───────────────────────────── GNOME Wayland Backend ─────────────────────────────

class GnomeWaylandTracker(BaseTracker):
    name = "GNOME Wayland Extension"
    status_note = "GNOME Wayland 扩展已连接（精确跟随窗口与层级）"
    compositor_manages_geometry = True
    compositor_manages_visibility = True

    _ATTACH_RETRY_MS = 1500
    _MAX_ATTACH_RETRIES = 10
    _SLOW_ATTACH_RETRY_MS = 30000  # 快速重试用完后不彻底放弃，改成低频继续试
    _needs_reattach = False
    _attach_retry_timer_id = 0
    _attach_retry_count = 0
    _last_attach_attempt_at = 0.0
    _desired_visible = True
    _sync_seq = 0
    _in_flight_sync: tuple[int, tuple[int, str, bool]] | None = None

    def __init__(self) -> None:
        self.proxy = Gio.DBusProxy.new_for_bus_sync(
            Gio.BusType.SESSION,
            Gio.DBusProxyFlags.NONE,
            None,
            GNOME_DBUS_NAME,
            GNOME_DBUS_PATH,
            GNOME_DBUS_NAME,
            None,
        )
        # Verify the extension is actually exported on the bus right now.
        self.proxy.call_sync(
            "Ping",
            None,
            Gio.DBusCallFlags.NONE,
            1000,
            None,
        )
        self._signal_hid = 0
        self._owner_sub_id = 0
        self._target_appeared_cb: Callable[[TargetWindow], None] | None = None
        self._reappeared_cb: Callable[[], None] | None = None
        self._attached_info: tuple[object, TargetWindow, str | None] | None = None
        self._last_sync_state: tuple[int, str, bool] | None = None
        self._needs_reattach = False
        self._attach_retry_timer_id = 0
        self._attach_retry_count = 0
        self._last_attach_attempt_at = 0.0
        self._desired_visible = True
        self._sync_seq = 0
        self._in_flight_sync = None
        self._bus = self.proxy.get_connection()
        if self._bus is not None:
            self._owner_sub_id = self._bus.signal_subscribe(
                "org.freedesktop.DBus",
                "org.freedesktop.DBus",
                "NameOwnerChanged",
                "/org/freedesktop/DBus",
                GNOME_DBUS_NAME,
                Gio.DBusSignalFlags.NONE,
                self._on_name_owner_changed,
            )

    @staticmethod
    def _parse_target_json(payload: str) -> TargetWindow | None:
        if not payload:
            return None
        d = json.loads(payload)
        if not d.get("found"):
            return None
        return TargetWindow(
            window_id=str(d["id"]),
            pid=int(d.get("pid", 0)),
            x=int(d["x"]),
            y=int(d["y"]),
            width=int(d["width"]),
            height=int(d["height"]),
            maximized=bool(d.get("maximized", False)),
            visible=bool(d.get("visible", True)),
            covered_by_other=bool(d.get("coveredByOther", False)),
            fully_covered=bool(d.get("fullyCovered", False)),
        )

    def subscribe_target_appeared(self, callback: Callable[[TargetWindow], None]) -> None:
        self._target_appeared_cb = callback
        if not self._signal_hid:
            self._signal_hid = self.proxy.connect("g-signal", self._on_proxy_signal)

    def subscribe_extension_reappeared(self, callback: Callable[[], None] | None) -> None:
        self._reappeared_cb = callback

    def _on_name_owner_changed(self, _conn, _sender, _path, _iface, _signal, params) -> None:
        _name, _old_owner, new_owner = params.unpack()
        self._sync_seq += 1
        self._in_flight_sync = None
        self._last_sync_state = None
        if not new_owner:
            self._cancel_attach_retry()
            return
        self._attach_retry_count = 0
        GLib.idle_add(self._handle_extension_reappeared)

    def _handle_extension_reappeared(self) -> bool:
        if self._reappeared_cb is not None:
            try:
                self._reappeared_cb()
            except Exception as exc:
                log(f"GNOME 扩展重启后重注册回调失败：{exc}")
            return False
        if self._attached_info is not None:
            gtk_window, target, title_hint = self._attached_info
            self.attach_overlay(gtk_window, target, title_hint=title_hint)
        return False

    def _on_proxy_signal(self, _proxy, _sender, signal_name: str, params) -> None:
        if signal_name != "TargetAppeared" or self._target_appeared_cb is None:
            return
        try:
            payload = params.unpack()[0]
            tw = self._parse_target_json(payload)
            if tw is not None:
                cb = self._target_appeared_cb
                GLib.idle_add(lambda: (cb(tw), GLib.SOURCE_REMOVE)[1])
        except Exception:
            pass

    def find_target(self, target_pid: int | None = None, title_hint: str | None = None) -> TargetWindow | None:
        try:
            res = self.proxy.call_sync(
                "GetTarget",
                GLib.Variant("(is)", (int(target_pid or 0), title_hint or "")),
                Gio.DBusCallFlags.NONE,
                1000,
                None,
            )
            tw = self._parse_target_json(res.unpack()[0])
            if tw is not None and tw.pid == os.getpid():
                return None
            return tw
        except Exception:
            return None

    def _cancel_attach_retry(self) -> None:
        tid = getattr(self, "_attach_retry_timer_id", 0)
        if tid:
            try:
                GLib.source_remove(tid)
            except Exception:
                pass
            self._attach_retry_timer_id = 0

    def _attach_retry_delay_ms(self) -> int:
        if self._attach_retry_count < self._MAX_ATTACH_RETRIES:
            return self._ATTACH_RETRY_MS
        return self._SLOW_ATTACH_RETRY_MS

    def _schedule_attach_retry(self) -> None:
        if self._attach_retry_timer_id:
            return
        self._attach_retry_timer_id = GLib.timeout_add(self._attach_retry_delay_ms(), self._retry_attach)

    def _retry_attach(self) -> bool:
        self._attach_retry_timer_id = 0
        if not self._needs_reattach or self._attached_info is None:
            return False
        gtk_window, target, title_hint = self._attached_info
        self.attach_overlay(gtk_window, target, title_hint=title_hint)
        if not self._needs_reattach:
            self.sync_overlay(gtk_window, target, self._desired_visible, title_hint=title_hint)
        return False

    def attach_overlay(self, gtk_window, target: TargetWindow, title_hint: str | None = None) -> None:
        if not self._needs_reattach:
            self._attach_retry_count = 0
            self._desired_visible = True
        self._attached_info = (gtk_window, target, title_hint)
        self._sync_seq += 1
        self._in_flight_sync = None
        self._last_sync_state = None
        self._last_attach_attempt_at = time.monotonic()
        self._cancel_attach_retry()  # 这次就是一次尝试：旧定时器作废，失败后按当前档位重新排
        try:
            self.proxy.call_sync(
                "AttachOverlay",
                GLib.Variant("(isis)", (os.getpid(), OVERLAY_TITLE, int(target.pid or 0), title_hint or "")),
                Gio.DBusCallFlags.NONE,
                1000,
                None,
            )
            self._needs_reattach = False
            self._attach_retry_count = 0
            self._cancel_attach_retry()
        except Exception as exc:
            self._needs_reattach = True
            self._attach_retry_count += 1
            if self._attach_retry_count <= self._MAX_ATTACH_RETRIES:
                log(f"GNOME 扩展 AttachOverlay 失败：{exc}")
            if self._attach_retry_count == self._MAX_ATTACH_RETRIES:
                log(f"GNOME 扩展连续 {self._MAX_ATTACH_RETRIES} 次挂载失败，改为每 {self._SLOW_ATTACH_RETRY_MS // 1000} 秒重试一次")
            self._schedule_attach_retry()

    def _on_sync_overlay_done(self, proxy, res, seq: int, state: tuple[int, str, bool]) -> None:
        if self._in_flight_sync is not None and self._in_flight_sync[0] == seq:
            self._in_flight_sync = None
        try:
            proxy.call_finish(res)
        except Exception as exc:
            if seq != self._sync_seq:
                return  # 旧回执：之后已经发过新的同步或重新挂载过，不再据此处理
            # 没拿到确认（含超时）：扩展那边可能已经照做了，也可能没有。清掉缓存，下次同步照发，
            # 否则「隐藏」超时但实际生效后，之后的「显示」都会被去重吞掉，浮层一直藏着
            self._last_sync_state = None
            if "Not overlay owner" in str(exc) and self._attached_info is not None:
                self._needs_reattach = True
                self._schedule_attach_retry()
            return
        if seq == self._sync_seq:
            self._last_sync_state = state

    def sync_overlay(self, gtk_window, target: TargetWindow, visible: bool, title_hint: str | None = None) -> None:
        self._attached_info = (gtk_window, target, title_hint)
        self._desired_visible = bool(visible)
        if self._needs_reattach:
            if (time.monotonic() - self._last_attach_attempt_at) >= (self._attach_retry_delay_ms() / 1000.0):
                self.attach_overlay(gtk_window, target, title_hint=title_hint)
            if self._needs_reattach:
                return
        state = (int(target.pid or 0), title_hint or "", bool(visible))
        # 有别的请求还在路上时不拿已确认的旧状态去重：比如「隐藏」在途时又要「显示」，
        # 已确认的还是「显示」，若在这里去重，隐藏回执一到浮层就一直藏着
        if self._in_flight_sync is None and state == self._last_sync_state:
            return
        if self._in_flight_sync is not None and self._in_flight_sync[1] == state:
            return
        seq = self._sync_seq + 1
        self._sync_seq = seq
        self._in_flight_sync = (seq, state)
        try:
            self.proxy.call(
                "SyncOverlay",
                GLib.Variant("(sisb)", (OVERLAY_TITLE, state[0], state[1], state[2])),
                Gio.DBusCallFlags.NONE,
                500,
                None,
                lambda proxy, res, s=seq, st=state: self._on_sync_overlay_done(proxy, res, s, st),
            )
        except Exception:
            if self._in_flight_sync == (seq, state):
                self._in_flight_sync = None
            self._last_sync_state = None  # 没发出去：之前在途的回执已作废，不能再拿旧缓存去重

    def detach_overlay(self, gtk_window) -> None:
        self._cancel_attach_retry()
        self._needs_reattach = False
        self._attach_retry_count = 0
        self._sync_seq += 1
        self._in_flight_sync = None
        self._attached_info = None
        self._last_sync_state = None
        try:
            self.proxy.call_sync(
                "DetachOverlay",
                GLib.Variant("(s)", (OVERLAY_TITLE,)),
                Gio.DBusCallFlags.NONE,
                500,
                None,
            )
        except Exception:
            pass

    def close(self) -> None:
        self._cancel_attach_retry()
        self._needs_reattach = False
        self._attach_retry_count = 0
        self._sync_seq += 1
        self._in_flight_sync = None
        if self._owner_sub_id and self._bus is not None:
            try:
                self._bus.signal_unsubscribe(self._owner_sub_id)
            except Exception:
                pass
            self._owner_sub_id = 0
        if self._signal_hid:
            try:
                self.proxy.disconnect(self._signal_hid)
            except Exception:
                pass
            self._signal_hid = 0
        self._target_appeared_cb = None
        self._reappeared_cb = None
        self._attached_info = None
        self._last_sync_state = None


# ───────────────────────────── KDE KWin Wayland Backend ─────────────────────────────

KWIN_SCRIPT_NAME = "antigravity-boot-animation"


class KWinWaylandTracker(BaseTracker):
    name = "KDE KWin Wayland"
    status_note = "KDE KWin 脚本已连接（精确跟随窗口）"
    compositor_manages_geometry = True
    compositor_manages_visibility = False

    _IFACE_XML = f"""
    <node>
      <interface name="{KWIN_DBUS_NAME}">
        <method name="ReportTarget">
          <arg type="s" name="jsonPayload" direction="in"/>
        </method>
      </interface>
    </node>
    """

    def __init__(self) -> None:
        self.bus = Gio.bus_get_sync(Gio.BusType.SESSION, None)
        try:
            has_owner = self.bus.call_sync(
                "org.freedesktop.DBus",
                "/org/freedesktop/DBus",
                "org.freedesktop.DBus",
                "NameHasOwner",
                GLib.Variant("(s)", (KWIN_DBUS_NAME,)),
                GLib.VariantType("(b)"),
                Gio.DBusCallFlags.NONE,
                500,
                None,
            ).unpack()[0]
            if has_owner:
                raise RuntimeError("已有实例正在使用 KWin 脚本桥接")
        except RuntimeError:
            raise
        except Exception:
            pass
        self.node_info = Gio.DBusNodeInfo.new_for_xml(self._IFACE_XML)
        self._reg_id = self.bus.register_object(
            KWIN_DBUS_PATH,
            self.node_info.interfaces[0],
            self._on_method,
            None,
            None,
        )
        self._name_id = Gio.bus_own_name_on_connection(
            self.bus, KWIN_DBUS_NAME, Gio.BusNameOwnerFlags.NONE, None, None
        )
        self._latest_target: TargetWindow | None = None
        self._script_id: int | None = None
        self._plugin_name = KWIN_SCRIPT_NAME
        self.kwin = None
        try:
            self._script_path = Path(__file__).resolve().parent.parent / "kwin-script" / "tracker.js"
            if not self._script_path.is_file():
                raise RuntimeError("找不到 KWin tracker.js")

            # Verify KWin Scripting D-Bus exists and load script with deterministic name
            self.kwin = Gio.DBusProxy.new_for_bus_sync(
                Gio.BusType.SESSION,
                Gio.DBusProxyFlags.NONE,
                None,
                "org.kde.KWin",
                "/Scripting",
                "org.kde.kwin.Scripting",
                None,
            )
            try:
                self.kwin.call_sync(
                    "unloadScript",
                    GLib.Variant("(s)", (self._plugin_name,)),
                    Gio.DBusCallFlags.NONE,
                    500,
                    None,
                )
            except Exception:
                pass
            res = self.kwin.call_sync(
                "loadScript",
                GLib.Variant("(ss)", (str(self._script_path), self._plugin_name)),
                Gio.DBusCallFlags.NONE,
                1500,
                None,
            )
            self._script_id = int(res.unpack()[0])
            if self._script_id < 0:
                raise RuntimeError("KWin loadScript 返回失败")
            self.kwin.call_sync("start", None, Gio.DBusCallFlags.NONE, 1500, None)
        except Exception:
            self.close()
            raise

    def _on_method(self, _conn, _sender, _path, _iface, method, params, invocation) -> None:
        if method == "ReportTarget":
            raw = params.unpack()[0]
            try:
                d = json.loads(raw)
                if d.get("found"):
                    self._latest_target = TargetWindow(
                        window_id=str(d.get("id", "")),
                        pid=int(d.get("pid", 0)),
                        x=int(d.get("x", 0)),
                        y=int(d.get("y", 0)),
                        width=int(d.get("width", 0)),
                        height=int(d.get("height", 0)),
                        maximized=bool(d.get("maximized", False)),
                        visible=bool(d.get("visible", True)),
                        covered_by_other=bool(d.get("coveredByOther", False)),
                        fully_covered=bool(d.get("fullyCovered", False)),
                    )
                else:
                    self._latest_target = None
            except Exception:
                pass
            invocation.return_value(None)

    def find_target(self, target_pid: int | None = None, title_hint: str | None = None) -> TargetWindow | None:
        return self._latest_target

    def close(self) -> None:
        try:
            if self._script_id is not None and self.kwin is not None:
                self.kwin.call_sync("unloadScript", GLib.Variant("(s)", (self._plugin_name,)), Gio.DBusCallFlags.NONE, 500, None)
        except Exception:
            pass
        self._script_id = None
        if self._reg_id:
            try:
                self.bus.unregister_object(self._reg_id)
            except Exception:
                pass
            self._reg_id = 0
        if self._name_id:
            try:
                Gio.bus_unown_name(self._name_id)
            except Exception:
                pass
            self._name_id = 0


# ───────────────────────────── Hyprland / Sway IPC ─────────────────────────────

class HyprlandTracker(BaseTracker):
    name = "Hyprland"
    status_note = "Hyprland IPC 已连接"

    def __init__(self) -> None:
        if not os.environ.get("HYPRLAND_INSTANCE_SIGNATURE"):
            raise RuntimeError("非 Hyprland 会话")
        self._socket_path: Path | None = self._find_socket_path()
        self._target_workspaces: dict[str, int] = {}
        self._last_sync_state: tuple[str, int, int, int, int, int] | None = None
        self._ipc_raw("j/version" if self._socket_path else None, fallback_args=["hyprctl", "version"])

    @staticmethod
    def _find_socket_path() -> Path | None:
        sig = os.environ.get("HYPRLAND_INSTANCE_SIGNATURE")
        if not sig:
            return None
        candidates: list[Path] = []
        xdg_rt = os.environ.get("XDG_RUNTIME_DIR")
        if xdg_rt:
            candidates.append(Path(xdg_rt) / "hypr" / sig / ".socket.sock")
        candidates.append(Path(f"/tmp/hypr/{sig}/.socket.sock"))
        for p in candidates:
            if p.is_socket():
                return p
        return None

    def _ipc_raw(self, socket_cmd: str | None, fallback_args: list[str], timeout: float = 0.5) -> str:
        sock_path = self._socket_path if (self._socket_path and self._socket_path.is_socket()) else self._find_socket_path()
        if sock_path is not None and socket_cmd is not None:
            self._socket_path = sock_path
            try:
                with socket.socket(socket.AF_UNIX, socket.SOCK_STREAM) as sock:
                    sock.settimeout(timeout)
                    sock.connect(str(sock_path))
                    sock.sendall(socket_cmd.encode("utf-8"))
                    chunks: list[bytes] = []
                    while True:
                        data = sock.recv(65536)
                        if not data:
                            break
                        chunks.append(data)
                    return b"".join(chunks).decode("utf-8", "replace")
            except OSError:
                self._socket_path = None
        return subprocess.check_output(fallback_args, timeout=timeout, text=True)

    def _ipc_json(self, endpoint: str):
        raw = self._ipc_raw(f"j/{endpoint}", fallback_args=["hyprctl", endpoint, "-j"])
        return json.loads(raw)

    def _ipc_batch(self, commands: list[str]) -> None:
        batch_str = " ; ".join(commands)
        resp = self._ipc_raw(f"[[BATCH]]{batch_str}", fallback_args=["hyprctl", "--batch", batch_str])
        compact = "".join(resp.split()).lower()
        if not compact or compact.replace("ok", "") != "":
            raise RuntimeError(f"Hyprland batch failed: {resp.strip()}")

    def find_target(self, target_pid: int | None = None, title_hint: str | None = None) -> TargetWindow | None:
        try:
            clients = self._ipc_json("clients")
        except Exception:
            return None
        active_ws_ids: set[int] = set()
        try:
            monitors = self._ipc_json("monitors")
            if isinstance(monitors, list):
                for m in monitors:
                    if isinstance(m, dict) and isinstance(m.get("activeWorkspace"), dict) and "id" in m["activeWorkspace"]:
                        active_ws_ids.add(int(m["activeWorkspace"]["id"]))
        except Exception:
            active_ws_ids = set()

        own_pid = os.getpid()
        best: tuple[int, TargetWindow, dict] | None = None
        for c in clients:
            if not isinstance(c, dict):
                continue
            if not c.get("mapped", True) or c.get("hidden", False):
                continue
            ws_info = c.get("workspace")
            ws_id = int(ws_info["id"]) if isinstance(ws_info, dict) and "id" in ws_info else None
            if active_ws_ids and ws_id is not None and ws_id not in active_ws_ids:
                continue
            title = c.get("title", "")
            if title == OVERLAY_TITLE:
                continue
            pid = int(c.get("pid", 0))
            if pid == own_pid:
                continue
            cls_lower = (c.get("class", "") or "").lower()
            if not title_hint and any(
                tag in cls_lower for tag in ("boot-animation", "antigravitybootanimation", "wynneceles")
            ):
                continue
            if title_hint:
                if title_hint.lower() not in title.lower():
                    continue
            elif target_pid:
                if pid != target_pid:
                    continue
            elif "antigravity" not in (cls_lower + " " + title.lower()):
                continue
            at = c.get("at", [0, 0])
            size = c.get("size", [0, 0])
            w, h = int(size[0]), int(size[1])
            if w < 300 or h < 200:
                continue
            area = w * h
            tw = TargetWindow(
                window_id=str(c.get("address", "")),
                pid=pid,
                x=int(at[0]),
                y=int(at[1]),
                width=w,
                height=h,
                maximized=bool(c.get("fullscreen", 0)),
                visible=True,
            )
            if best is None or area > best[0]:
                best = (area, tw, c)

        if best is None:
            return None

        _, tw, target_c = best
        target_ws = target_c.get("workspace")
        target_ws_id = int(target_ws["id"]) if isinstance(target_ws, dict) and "id" in target_ws else 0
        self._target_workspaces[tw.window_id] = target_ws_id
        target_fhid = int(target_c.get("focusHistoryID", 10**9))
        tx1, ty1, tx2, ty2 = tw.x, tw.y, tw.x + tw.width, tw.y + tw.height
        covered = False
        fully_covered = False
        for c in clients:
            if not isinstance(c, dict) or not c.get("mapped", True) or c.get("hidden", False):
                continue
            if c.get("title", "") == OVERLAY_TITLE:
                continue
            cpid = int(c.get("pid", 0))
            if cpid == own_pid or (tw.pid and cpid == tw.pid):
                continue
            cws = c.get("workspace")
            cws_id = int(cws["id"]) if isinstance(cws, dict) and "id" in cws else 0
            if target_ws_id and cws_id != target_ws_id:
                continue
            is_fs = bool(c.get("fullscreen", 0))
            is_above_floating = bool(c.get("floating", False)) and int(c.get("focusHistoryID", 10**9)) < target_fhid
            if not is_fs and not is_above_floating:
                continue
            cat = c.get("at", [0, 0])
            csize = c.get("size", [0, 0])
            ox, oy, ow, oh = int(cat[0]), int(cat[1]), int(csize[0]), int(csize[1])
            if ow <= 0 or oh <= 0:
                continue
            if ox < tx2 and (ox + ow) > tx1 and oy < ty2 and (oy + oh) > ty1:
                covered = True
                if ox <= tx1 and oy <= ty1 and (ox + ow) >= tx2 and (oy + oh) >= ty2:
                    fully_covered = True
        tw.covered_by_other = covered
        tw.fully_covered = fully_covered
        return tw

    def attach_overlay(self, gtk_window, target: TargetWindow, title_hint: str | None = None) -> None:
        self._last_sync_state = None
        self.sync_overlay(gtk_window, target, True, title_hint=title_hint)

    def sync_overlay(self, gtk_window, target: TargetWindow, visible: bool, title_hint: str | None = None) -> None:
        if not visible:
            self._last_sync_state = None
            return
        ws_id = self._target_workspaces.get(target.window_id, 0)
        state = (target.window_id, target.x, target.y, target.width, target.height, ws_id)
        if state == self._last_sync_state:
            return
        try:
            self._ipc_batch(
                [
                    f"dispatch setfloating title:^{OVERLAY_TITLE}$",
                    f"dispatch resizewindowpixel exact {target.width} {target.height},title:^{OVERLAY_TITLE}$",
                    f"dispatch movewindowpixel exact {target.x} {target.y},title:^{OVERLAY_TITLE}$",
                ]
            )
            self._last_sync_state = state
        except Exception:
            pass

    def detach_overlay(self, gtk_window) -> None:
        self._last_sync_state = None


# ───────────────────────────── Fallback Wayland Backend ─────────────────────────────

class FallbackTracker(BaseTracker):
    name = "Wayland Fallback"
    can_track_windows = False
    supports_loop_background = False

    def __init__(self, note: str) -> None:
        self.status_note = note

    def find_target(self, target_pid: int | None = None, title_hint: str | None = None) -> TargetWindow | None:
        pids = [target_pid] if target_pid else find_antigravity_pids()
        if not pids and not title_hint:
            return None
        gi.require_version("Gdk", "4.0")
        from gi.repository import Gdk

        display = Gdk.Display.get_default()
        if display is not None:
            mons = display.get_monitors()
            if mons.get_n_items() > 0:
                geom = mons.get_item(0).get_geometry()
                w = max(480, min(960, int(geom.width * 0.5)))
                h = max(270, min(540, int(geom.height * 0.5)))
                x = geom.x + max(0, (geom.width - w) // 2)
                y = geom.y + max(0, (geom.height - h) // 2)
                return TargetWindow(
                    window_id="fallback",
                    pid=pids[0] if pids else 0,
                    x=x,
                    y=y,
                    width=w,
                    height=h,
                    maximized=False,
                )
        return TargetWindow(
            window_id="fallback", pid=pids[0] if pids else 0, x=0, y=0, width=800, height=450, maximized=False
        )


def try_connect_gnome_tracker() -> GnomeWaylandTracker | None:
    try:
        return GnomeWaylandTracker()
    except Exception:
        return None


def _diagnose_gnome_extension_note() -> str:
    default_note = (
        "GNOME 扩展已安装但尚未载入：请注销并重新登录一次系统桌面"
        "（仅重启 Antigravity 不会加载新扩展），重登后即可自动覆盖启动动画并固定贴合在 Antigravity 窗口上。"
    )
    try:
        bus = Gio.bus_get_sync(Gio.BusType.SESSION, None)
        res = bus.call_sync(
            "org.gnome.Shell",
            "/org/gnome/Shell",
            "org.gnome.Shell.Extensions",
            "GetExtensionInfo",
            GLib.Variant("(s)", (GNOME_EXT_UUID,)),
            GLib.VariantType("(a{sv})"),
            Gio.DBusCallFlags.NONE,
            800,
            None,
        )
        info = res.unpack()[0]
        if not info:
            return default_note
        err = info.get("error")
        if err:
            return f"GNOME 扩展加载出错：{err}（当前为通用浮层模式）"
        if info.get("enabled") is False:
            return (
                f"GNOME 扩展已载入但未启用：请运行 gnome-extensions enable {GNOME_EXT_UUID}"
                "（或在扩展管理中开启），开启后将自动热切换。"
            )
    except Exception:
        pass
    return default_note


def create_tracker() -> BaseTracker:
    if not is_wayland_session():
        try:
            return X11Tracker()
        except Exception as exc:
            log(f"X11 追踪初始化失败：{exc}")

    de = desktop_environment()
    if "gnome" in de or "ubuntu" in de:
        try:
            return GnomeWaylandTracker()
        except Exception as exc:
            ext_installed = (Path.home() / ".local" / "share" / "gnome-shell" / "extensions" / GNOME_EXT_UUID).is_dir()
            if ext_installed:
                note = _diagnose_gnome_extension_note()
            else:
                note = "未检测到 GNOME 窗口跟随扩展（当前为通用浮层模式）"
            log(f"GNOME 扩展暂未激活（{exc}），使用兜底模式")
            return FallbackTracker(note)

    if "kde" in de or "plasma" in de:
        try:
            return KWinWaylandTracker()
        except Exception as exc:
            log(f"KWin 追踪初始化失败（{exc}），使用兜底模式")
            return FallbackTracker("KDE KWin 脚本未连接（当前为通用浮层模式）")

    if os.environ.get("HYPRLAND_INSTANCE_SIGNATURE"):
        try:
            return HyprlandTracker()
        except Exception as exc:
            log(f"Hyprland 追踪初始化失败（{exc}）")

    return FallbackTracker("当前合成器不支持外部窗口定位（通用浮层模式）")
