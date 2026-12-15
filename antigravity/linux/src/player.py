# Copyright (C) 2026 wynneceles
# This program is free software under the GNU General Public License v3.

from __future__ import annotations

import ctypes
import ctypes.util
import math
import time
from enum import Enum
from pathlib import Path
from typing import Callable

import gi

gi.require_version("Gtk", "4.0")
gi.require_version("Gdk", "4.0")
gi.require_version("Gst", "1.0")
from gi.repository import Gdk, GLib, Gst, Gtk  # noqa: E402

from config import Config  # noqa: E402
from logger import log  # noqa: E402
from media import ResolvedMedia  # noqa: E402
from subtitles import SubtitleOverlay  # noqa: E402
from window_tracker import OVERLAY_TITLE, BaseTracker, TargetWindow, X11Tracker  # noqa: E402

_CSS_INSTALLED = False

_OVERLAY_CSS = b"""
window.agba-overlay {
    background-color: transparent;
    background-image: none;
    box-shadow: none;
    border: none;
}
.agba-video-clip {
    border-radius: 12px;
}
.agba-video-clip.maximized {
    border-radius: 0px;
}
.agba-intro-bg {
    background-color: #000000;
}
button.agba-skip {
    min-width: 72px;
    min-height: 28px;
    padding: 0 12px;
    border-radius: 14px;
    background-color: rgba(0, 0, 0, 0.72);
    background-image: none;
    border: 1px solid rgba(255, 255, 255, 0.35);
    color: #ffffff;
    font-size: 13px;
    font-weight: 500;
    box-shadow: none;
}
button.agba-skip:hover {
    background-color: rgba(0, 0, 0, 0.85);
    border-color: rgba(255, 255, 255, 0.55);
}
"""


def _ensure_overlay_css() -> None:
    global _CSS_INSTALLED
    if _CSS_INSTALLED:
        return
    display = Gdk.Display.get_default()
    if display is None:
        return
    provider = Gtk.CssProvider()
    provider.load_from_data(_OVERLAY_CSS)
    Gtk.StyleContext.add_provider_for_display(display, provider, Gtk.STYLE_PROVIDER_PRIORITY_APPLICATION)
    _CSS_INSTALLED = True


_INPUT_REGION_LIBS = None


class _CairoRectangleInt(ctypes.Structure):
    _fields_ = [("x", ctypes.c_int), ("y", ctypes.c_int), ("width", ctypes.c_int), ("height", ctypes.c_int)]


def _set_surface_input_region(surface: Gdk.Surface, click_through: bool, width: int, height: int) -> None:
    """Apply Gdk.Surface input region via ctypes so click-through works even without python3-gi-cairo."""
    global _INPUT_REGION_LIBS
    if _INPUT_REGION_LIBS is None:
        libgtk = ctypes.CDLL(ctypes.util.find_library("gtk-4"))
        libcairo = ctypes.CDLL(ctypes.util.find_library("cairo"))
        ctypes.pythonapi.PyCapsule_GetPointer.argtypes = [ctypes.py_object, ctypes.c_char_p]
        ctypes.pythonapi.PyCapsule_GetPointer.restype = ctypes.c_void_p
        libgtk.gdk_surface_set_input_region.argtypes = [ctypes.c_void_p, ctypes.c_void_p]
        libcairo.cairo_region_create.restype = ctypes.c_void_p
        libcairo.cairo_region_create_rectangle.argtypes = [ctypes.POINTER(_CairoRectangleInt)]
        libcairo.cairo_region_create_rectangle.restype = ctypes.c_void_p
        libcairo.cairo_region_destroy.argtypes = [ctypes.c_void_p]
        _INPUT_REGION_LIBS = (libgtk, libcairo)

    libgtk, libcairo = _INPUT_REGION_LIBS
    surf_ptr = ctypes.pythonapi.PyCapsule_GetPointer(surface.__gpointer__, None)
    if click_through:
        region = libcairo.cairo_region_create()
    else:
        rect = _CairoRectangleInt(0, 0, max(1, int(width)), max(1, int(height)))
        region = libcairo.cairo_region_create_rectangle(ctypes.byref(rect))
    try:
        libgtk.gdk_surface_set_input_region(surf_ptr, region)
    finally:
        libcairo.cairo_region_destroy(region)


def _make_audio_sink() -> Gst.Element:
    for factory in ("pipewiresink", "pulsesink", "autoaudiosink", "alsasink"):
        el = Gst.ElementFactory.make(factory, None)
        if el is not None:
            return el
    return Gst.ElementFactory.make("fakesink", None)


def _has_hardware_decoder(caps) -> bool:
    # Element type flags are ORed by GStreamer: DECODER | HARDWARE would also match
    # software decoders, so list video decoders first and test HARDWARE separately.
    kind = Gst.ELEMENT_FACTORY_TYPE_DECODER | Gst.ELEMENT_FACTORY_TYPE_MEDIA_VIDEO
    factories = Gst.ElementFactory.list_get_elements(kind, Gst.Rank.MARGINAL)
    usable = Gst.ElementFactory.list_filter(factories, caps, Gst.PadDirection.SINK, False)
    return any(f.list_is_type(Gst.ELEMENT_FACTORY_TYPE_HARDWARE) for f in usable)


def _is_missing_video_decoder(msg: Gst.Message) -> bool:
    # With a playable audio track playbin only reports the missing video decoder and
    # keeps going, which would leave sound over a black overlay.
    info = msg.get_structure() if msg.type == Gst.MessageType.ELEMENT else None
    return info is not None and info.get_name() == "missing-plugin" and "video/" in info.to_string()


def _select_decoder(_bin, _pad, caps, factory, software_only: bool = False):
    """Prefer hardware video decoders; machines without one keep software decoding."""
    video_decoder = Gst.ELEMENT_FACTORY_TYPE_DECODER | Gst.ELEMENT_FACTORY_TYPE_MEDIA_VIDEO
    if not factory.list_is_type(video_decoder):
        return 0  # GST_AUTOPLUG_SELECT_TRY; leave audio and parsers alone.
    hardware = factory.list_is_type(Gst.ELEMENT_FACTORY_TYPE_HARDWARE)
    if software_only:
        return 2 if hardware else 0  # GST_AUTOPLUG_SELECT_SKIP
    return 2 if not hardware and _has_hardware_decoder(caps) else 0


def _make_playbin(name: str, software_only: bool = False) -> Gst.Element:
    def setup(_playbin, element):
        factory = element.get_factory()
        if factory and factory.get_name() == "decodebin":
            element.connect("autoplug-select", _select_decoder, software_only)

    pb = Gst.ElementFactory.make("playbin", name)
    if pb is None:
        raise RuntimeError("缺少 GStreamer playbin")
    pb.connect("element-setup", setup)
    return pb


class _GreenFrameGuard:
    """Reject uniform RGBx green frames produced by VA-API after a loop seek."""

    _SAMPLE_STEP = 508  # 127 four-byte pixels

    def __init__(self) -> None:
        self.dropped = 0
        self.checked = 0

    def is_bad(self, data: bytes) -> bool:
        if not data:
            return False
        # Sample only aligned RGBx pixels; compare every channel exactly against
        # the observed green-frame constant (R=0, G=73, B=0) instead of guessing a
        # generic threshold. Pure black frames (G=0) do not match and survive.
        n = len(data) - 3
        step = self._SAMPLE_STEP
        bad = good = 0
        for i in range(0, n, step):
            if data[i] == 0 and data[i + 1] == 73 and data[i + 2] == 0:
                bad += 1
            else:
                good += 1
        return bad > good  # majority of sampled pixels are the green constant

    def probe(self, _pad, info):
        buf = info.get_buffer()
        if buf is None:
            return Gst.PadProbeReturn.OK
        self.checked += 1
        # PyGObject copies the whole mapped frame to bytes. Only pay that cost
        # for a suspect frame; a real green flash is uniform across the image.
        pixels = buf.get_size() // 4
        if not pixels:
            return Gst.PadProbeReturn.OK
        for index in (pixels // 2, pixels // 4, pixels * 3 // 4):
            if buf.extract_dup(index * 4, 3) != b"\x00\x49\x00":
                return Gst.PadProbeReturn.OK
        ok, mapinfo = buf.map(Gst.MapFlags.READ)
        if not ok:
            return Gst.PadProbeReturn.OK
        try:
            if self.is_bad(mapinfo.data):
                self.dropped += 1
                return Gst.PadProbeReturn.DROP
        finally:
            buf.unmap(mapinfo)
        return Gst.PadProbeReturn.OK


def _install_green_guard(sink: Gst.Element) -> _GreenFrameGuard | None:
    pad = sink.get_static_pad("sink")
    if pad is None:
        return None
    guard = _GreenFrameGuard()
    pad.add_probe(Gst.PadProbeType.BUFFER, guard.probe)
    return guard


def _make_sysmem_video_filter(name: str = "sysmem-video-filter") -> Gst.Element | None:
    # Force SystemMemory so the sink uploads plain buffers instead of importing
    # VA-API DMABufs; vah265dec negotiates video/x-raw(SystemMemory) fine.
    vf = Gst.ElementFactory.make("capsfilter", name)
    if vf is None:
        return None
    vf.set_property("caps", Gst.Caps.from_string("video/x-raw(memory:SystemMemory)"))
    return vf


def preroll_intro(intro_path: Path, volume: float) -> tuple[Gst.Element, Gst.Element] | None:
    """Pre-decode frame 0 of the intro video while Antigravity is booting."""
    Gst.init(None)
    sink = Gst.ElementFactory.make("gtk4paintablesink", None)
    if sink is None:
        return None
    _install_green_guard(sink)
    try:
        pb = _make_playbin("intro-preroll-playbin")
    except RuntimeError:
        return None
    pb.set_property("uri", intro_path.resolve().as_uri())
    pb.set_property("video-sink", sink)
    pb.set_property("audio-sink", _make_audio_sink())
    pb.set_property("volume", float(volume))
    vf = _make_sysmem_video_filter("intro-preroll-video-filter")
    if vf is not None:
        pb.set_property("video-filter", vf)
    pb.set_state(Gst.State.PAUSED)
    return pb, sink


class Phase(str, Enum):
    INTRO = "intro"
    REVEALED = "revealed"
    ENDING = "ending"
    DONE = "done"


class Show:
    """Manages one overlay playback session anchored over Antigravity's main window."""

    def __init__(
        self,
        app: Gtk.Application,
        tracker: BaseTracker,
        media: ResolvedMedia,
        target: TargetWindow,
        config: Config,
        with_intro: bool,
        on_done: Callable[["Show"], None],
        title_hint: str | None = None,
        prerolled_intro: tuple[Gst.Element, Gst.Element] | None = None,
    ) -> None:
        Gst.init(None)
        _ensure_overlay_css()

        self.app = app
        self.tracker = tracker
        self.media = media
        self.target = target
        self.config = config
        self.with_intro = with_intro
        self.on_done = on_done
        self.title_hint = title_hint

        self.phase = Phase.INTRO if with_intro else Phase.REVEALED
        self.paused = False
        self.in_loop_audio = not with_intro
        self.intro_gone = not with_intro
        self.current_sub = -1
        self._can_track_windows = bool(getattr(tracker, "can_track_windows", True))
        self._supports_loop_background = bool(getattr(tracker, "supports_loop_background", True))
        self._click_through = (not with_intro) or (not self._can_track_windows)
        self._sleeping = False
        self._last_layout: tuple[int, int, bool] | None = None
        self._last_visible = True
        self._fully_covered = bool(target.fully_covered)
        self._drag_quiet = False
        self._drag_quiet_timer_id = 0
        self._loop_is_playing = False
        self._follow_interval_ms = 0
        self._attached = False
        self._connected_surface = None
        self._last_input_region_state: tuple[int, bool, int, int] | None = None

        self._follow_timer_id = 0
        self._pos_timer_id = 0
        self._alpha_timer_id = 0
        self._intro_fade_timer_id = 0
        self._vol_timer_id = 0
        self._intro_bus_watch_id = 0
        self._first_frame_handler = 0
        self.intro_paintable = None
        self._loop_bus_watch_id = 0

        self._loop_uri = media.loop_path.resolve().as_uri()
        self._intro_uri = media.intro_path.resolve().as_uri()
        self._current_alpha = 1.0 if with_intro else 0.0
        self._current_volume = float(config.intro_volume) if with_intro else 0.0
        self._started_at = time.monotonic()
        self._first_frame_logged = False
        self._loop_seg_armed = False
        # Each pipeline may be rebuilt once with software decoding after an error.
        self._intro_software = False
        self._loop_software = False
        self._intro_pos_ns = 0

        # Build GTK4 transparent overlay window
        self.window = Gtk.Window(application=app)
        self.window.set_title(OVERLAY_TITLE)
        self.window.set_decorated(False)
        self.window.set_deletable(False)
        self.window.set_resizable(True)
        self.window.set_focusable(False)
        self.window.add_css_class("agba-overlay")
        initial_size = self._layout_size(target, 300, 200)
        self.window.set_default_size(*initial_size)
        if not self._supports_loop_background and not with_intro:
            self.loop_sink = None
            self.loop_paintable = None
            self.loop_picture = None
            self.loop_bin = None
            self.intro_sink = None
            self.intro_bin = None
            self.intro_picture = None
            self.sub_view = None
            self.skip_button = None
            log("当前窗口追踪后端不支持常驻循环背景，已跳过开启")
            GLib.idle_add(self.teardown)
            return

        self.root_overlay = Gtk.Overlay()
        self.root_overlay.set_can_focus(False)
        self.window.set_child(self.root_overlay)

        self.video_frame = Gtk.Overlay()
        self.video_frame.set_can_target(False)
        self.video_frame.set_can_focus(False)
        self.video_frame.set_overflow(Gtk.Overflow.HIDDEN)
        self.video_frame.add_css_class("agba-video-clip")
        if target.maximized:
            self.video_frame.add_css_class("maximized")
        if with_intro:
            self.video_frame.add_css_class("agba-intro-bg")
        self.video_frame.set_opacity(self._current_alpha)
        self.root_overlay.set_child(self.video_frame)

        # GStreamer pipelines with gtk4paintablesink
        self.loop_sink = Gst.ElementFactory.make("gtk4paintablesink", None)
        if self.loop_sink is None:
            raise RuntimeError("缺少 GStreamer 插件 gstreamer1.0-gtk4 (gtk4paintablesink)")
        self.loop_green_guard = _install_green_guard(self.loop_sink)
        self.loop_paintable = self.loop_sink.get_property("paintable")
        self.loop_picture = Gtk.Picture.new_for_paintable(self.loop_paintable)
        self.loop_picture.set_content_fit(Gtk.ContentFit.COVER)
        self.loop_picture.set_can_shrink(True)
        self.loop_picture.set_can_target(False)
        self.loop_picture.set_hexpand(True)
        self.loop_picture.set_vexpand(True)
        self.video_frame.set_child(self.loop_picture)

        self.loop_bin = self._build_loop_bin()

        self.intro_sink = None
        self.intro_bin = None
        self.intro_picture: Gtk.Picture | None = None
        if with_intro:
            if prerolled_intro is not None:
                self.intro_bin, self.intro_sink = prerolled_intro
                self.intro_bin.set_property("volume", self._current_volume)
                bus = self.intro_bin.get_bus()
                bus.add_signal_watch()
                self._intro_bus_watch_id = bus.connect("message", self._on_intro_bus_message)
            else:
                self.intro_sink = Gst.ElementFactory.make("gtk4paintablesink", None)
                _install_green_guard(self.intro_sink)
                self.intro_bin = self._build_intro_bin()
            self.intro_paintable = self.intro_sink.get_property("paintable")
            self.intro_picture = Gtk.Picture.new_for_paintable(self.intro_paintable)
            self.intro_picture.set_content_fit(Gtk.ContentFit.COVER)
            self.intro_picture.set_can_shrink(True)
            self.intro_picture.set_can_target(False)
            self.intro_picture.set_hexpand(True)
            self.intro_picture.set_vexpand(True)
            self.video_frame.add_overlay(self.intro_picture)

            self._first_frame_handler = self.intro_paintable.connect("invalidate-contents", self._on_first_frame)

        # Subtitles live in an independent overlay layer so they stay opaque during fade
        self.sub_view = SubtitleOverlay(width_ratio=config.subtitle_width_ratio)
        self.sub_view.set_viewport_size(*initial_size)
        self.root_overlay.add_overlay(self.sub_view)

        # Skip button in top-right (matching macOS maxX-90, maxY-72)
        self.skip_button = Gtk.Button(label="跳过 ›")
        self.skip_button.add_css_class("agba-skip")
        self.skip_button.set_halign(Gtk.Align.END)
        self.skip_button.set_valign(Gtk.Align.START)
        self.skip_button.set_margin_top(28)
        self.skip_button.set_margin_end(18)
        self.skip_button.set_focus_on_click(False)
        self.skip_button.set_cursor_from_name("pointer")
        self.skip_button.connect("clicked", lambda _b: self.skip_intro())
        self.skip_button.set_visible(with_intro and self._can_track_windows)
        self.root_overlay.add_overlay(self.skip_button)

        if isinstance(self.tracker, X11Tracker):
            self.window.connect("realize", self.tracker.prepare_overlay)
        self.window.connect("map", self._on_window_mapped)
        self.window.connect("notify::default-width", lambda *_: self._reapply_input_region())
        self.window.connect("notify::default-height", lambda *_: self._reapply_input_region())

        self.window.present()
        self._apply_target_rect(target)

        if with_intro:
            self._set_bin_state(self.loop_bin, Gst.State.PAUSED, self._recover_loop)
            self._loop_is_playing = False
            self._set_bin_state(self.intro_bin, Gst.State.PLAYING, self._recover_intro)
            log(f"开始播放开屏动画，Antigravity 窗口 {target.window_id} ({target.width}x{target.height})")
        else:
            self._sync_loop_playback_state()
            log(f"直接开启循环背景，Antigravity 窗口 {target.window_id} ({target.width}x{target.height})")
            self._ramp_video_alpha(config.residual_alpha, config.fade_duration_seconds)

        if with_intro:
            self._pos_timer_id = GLib.timeout_add(33, self._poll_playback)
        self._follow_interval_ms = self._desired_follow_interval_ms()
        self._follow_timer_id = GLib.timeout_add(self._follow_interval_ms, self._follow_tick)
        watch_geom = getattr(self.tracker, "watch_window_geometry", None)
        if callable(watch_geom):
            watch_geom(self._on_target_configure)
        sub_reappear = getattr(self.tracker, "subscribe_extension_reappeared", None)
        if callable(sub_reappear):
            sub_reappear(self._on_tracker_reappeared)

    def _on_target_configure(self) -> None:
        # Keep the last loop frame visible while the target moves.
        if self.phase in (Phase.DONE, Phase.ENDING) or not self._attached:
            return
        if not self._last_visible:
            return
        if self._sleeping or self._fully_covered or self.tracker is None:
            return
        if self.phase == Phase.REVEALED and isinstance(self.tracker, X11Tracker):
            # StructureNotify also reports stacking changes (including our remap).
            t = self.target
            geom = self.tracker.target_geometry(t)
            if geom is not None and geom != (t.x, t.y, t.width, t.height):
                self.tracker.move_overlay(self.window, geom, t.occluders)
                t.x, t.y, t.width, t.height = geom
                self._begin_drag_quiet()
            return
        fast = getattr(self.tracker, "sync_overlay_fast", None)
        if callable(fast) and fast(self.window, title_hint=self.title_hint):
            return
        found = self.tracker.find_target(
            target_pid=self.target.pid if self.target.pid > 0 and not self.title_hint else None,
            title_hint=self.title_hint,
        )
        if found is None or not found.visible:
            return
        self.target = found
        self._apply_target_rect(found)

    def _begin_drag_quiet(self) -> None:
        if not self._drag_quiet:
            self._drag_quiet = True
            # After skip, stop compositing the fading intro on top of the loop; the
            # running fade still releases it once the volume ramp has finished.
            if self.intro_gone and self.intro_picture is not None:
                self.intro_picture.set_visible(False)
            # A loop-only launch can still be fading in. Finish that ramp once
            # instead of invalidating the full overlay on every drag frame.
            if self.phase == Phase.REVEALED and self.intro_gone and self._alpha_timer_id:
                GLib.source_remove(self._alpha_timer_id)
                self._alpha_timer_id = 0
                self._current_alpha = self.config.residual_alpha
                self.video_frame.set_opacity(self._current_alpha)
            self._sync_loop_playback_state()
        if self._drag_quiet_timer_id:
            GLib.source_remove(self._drag_quiet_timer_id)
        self._drag_quiet_timer_id = GLib.timeout_add(180, self._end_drag_quiet)

    def _end_drag_quiet(self) -> bool:
        self._drag_quiet_timer_id = 0
        if self._drag_quiet:
            self._drag_quiet = False
            if self.phase == Phase.REVEALED:
                # Recheck minimization and occlusion before resuming playback.
                self._follow_tick()
        return GLib.SOURCE_REMOVE

    def _build_intro_bin(self) -> Gst.Element:
        pb = _make_playbin("intro-playbin", self._intro_software)
        pb.set_property("uri", self._intro_uri)
        pb.set_property("video-sink", self.intro_sink)
        pb.set_property("audio-sink", _make_audio_sink())
        pb.set_property("volume", self._current_volume)
        vf = _make_sysmem_video_filter("intro-video-filter")
        if vf is not None:
            pb.set_property("video-filter", vf)
        bus = pb.get_bus()
        bus.add_signal_watch()
        self._intro_bus_watch_id = bus.connect("message", self._on_intro_bus_message)
        return pb

    def _build_loop_bin(self) -> Gst.Element:
        pb = _make_playbin("loop-playbin", self._loop_software)
        pb.set_property("uri", self._loop_uri)
        pb.set_property("video-sink", self.loop_sink)
        fakesink = Gst.ElementFactory.make("fakesink", None)
        fakesink.set_property("sync", True)
        pb.set_property("audio-sink", fakesink)
        pb.set_property("mute", True)
        # Strip GST_PLAY_FLAG_AUDIO (0x2) so loop clips with an audio stream stay silent and synced.
        flags = pb.get_property("flags")
        pb.set_property("flags", int(flags) & ~2)
        # gtk4paintablesink imports VA-API DMABufs directly; the frame right after each
        # loop seek restart renders as a green flash. Forcing SystemMemory makes the
        # sink upload plain buffers instead, which removes the flash (verified frame-
        # accurate over multiple loop restarts) while keeping hardware decoding.
        vf = _make_sysmem_video_filter("loop-video-filter")
        if vf is not None:
            pb.set_property("video-filter", vf)
        bus = pb.get_bus()
        bus.add_signal_watch()
        self._loop_bus_watch_id = bus.connect("message", self._on_loop_bus_message)
        return pb

    def _on_tracker_reappeared(self) -> None:
        if self.phase == Phase.DONE or not self._attached:
            return
        log("GNOME 扩展重新上线，重新注册浮层")
        self.tracker.attach_overlay(self.window, self.target, title_hint=self.title_hint)
        self.tracker.sync_overlay(self.window, self.target, self._last_visible, title_hint=self.title_hint)

    def _on_first_frame(self, *_args) -> None:
        if not self._first_frame_logged:
            self._first_frame_logged = True
            elapsed_ms = int((time.monotonic() - self._started_at) * 1000)
            log(f"第一帧出画面，用时 {elapsed_ms}ms")

    def _on_window_mapped(self, *_args) -> None:
        if not self._attached:
            self._attached = True
            self.tracker.attach_overlay(self.window, self.target, title_hint=self.title_hint)
            if (
                not isinstance(self.tracker, X11Tracker)
                and not getattr(self.tracker, "compositor_manages_geometry", False)
                and self._can_track_windows
                and self.target.maximized
            ):
                self.window.maximize()
        surface = self.window.get_surface()
        if surface is not None and surface is not self._connected_surface:
            self._connected_surface = surface
            surface.connect("notify::width", lambda *_: self._on_surface_resized())
            surface.connect("notify::height", lambda *_: self._on_surface_resized())
        self._reapply_input_region(force=True)

    def _on_surface_resized(self) -> None:
        surface = self.window.get_surface()
        if surface is not None:
            w = max(1, surface.get_width())
            h = max(1, surface.get_height())
            self.sub_view.set_viewport_size(w, h)
        self._reapply_input_region()

    def _reapply_input_region(self, force: bool = False) -> None:
        surface = self.window.get_surface()
        if surface is None:
            return
        w = max(1, self.window.get_width() or self.target.width)
        h = max(1, self.window.get_height() or self.target.height)
        state = (id(surface), self._click_through, w, h)
        if not force and state == self._last_input_region_state:
            return
        self._last_input_region_state = state
        try:
            _set_surface_input_region(surface, self._click_through, w, h)
        except Exception as exc:
            log(f"设置点击穿透区域失败：{exc}")
        self.tracker.set_click_through(self.window, self._click_through)

    def _set_click_through(self, enabled: bool) -> None:
        if self._click_through == enabled:
            return
        self._click_through = enabled
        self._reapply_input_region(force=True)

    def _layout_size(self, target: TargetWindow, min_width: int = 200, min_height: int = 160) -> tuple[int, int]:
        # X11 reports device pixels; GTK sizes and child positions are logical.
        scale = self.window.get_scale_factor() if isinstance(self.tracker, X11Tracker) else 1
        return max(min_width, target.width) // scale, max(min_height, target.height) // scale

    def _apply_target_rect(self, t: TargetWindow) -> None:
        w, h = self._layout_size(t)
        state = (w, h, t.maximized)
        if state != self._last_layout:
            self._last_layout = state
            if not getattr(self.tracker, "compositor_manages_geometry", False):
                self.window.set_default_size(w, h)
            self.sub_view.set_viewport_size(w, h)
            if t.maximized:
                self.video_frame.add_css_class("maximized")
            else:
                self.video_frame.remove_css_class("maximized")
        if self._attached:
            self.tracker.sync_overlay(self.window, t, self._last_visible, title_hint=self.title_hint)

    def _sync_loop_playback_state(self) -> None:
        if self.loop_bin is None:
            return
        if self.phase == Phase.REVEALED:
            want_play = bool(
                self.intro_gone
                and not self.paused
                and not self._sleeping
                and self._last_visible
                and not self._fully_covered
                and not self._drag_quiet
            )
        elif self.phase == Phase.ENDING:
            want_play = bool(
                self._loop_is_playing
                and self.intro_gone
                and not self.paused
                and not self._sleeping
                and self._last_visible
                and not self._fully_covered
                and not self._drag_quiet
                and self.config.loop_background
                and self._supports_loop_background
            )
        else:
            want_play = False
        if want_play != self._loop_is_playing:
            self._loop_is_playing = want_play
            state = Gst.State.PLAYING if want_play else Gst.State.PAUSED
            self._set_bin_state(self.loop_bin, state, self._recover_loop)

    def _desired_follow_interval_ms(self) -> int:
        if self._sleeping or not self._last_visible or self._fully_covered:
            return 250
        if getattr(self.tracker, "compositor_manages_geometry", False):
            return 200
        return 66

    def _update_follow_interval(self) -> bool:
        if self.phase == Phase.DONE:
            return False
        desired = self._desired_follow_interval_ms()
        if desired == self._follow_interval_ms:
            return False
        self._follow_interval_ms = desired
        if self._follow_timer_id:
            GLib.source_remove(self._follow_timer_id)
        self._follow_timer_id = GLib.timeout_add(desired, self._follow_tick)
        return True

    def _follow_tick(self) -> bool:
        if self.phase == Phase.DONE:
            self._follow_timer_id = 0
            return GLib.SOURCE_REMOVE
        if self.phase == Phase.ENDING and not self._last_visible:
            return GLib.SOURCE_CONTINUE
        if self._sleeping:
            self._sync_loop_playback_state()
            return GLib.SOURCE_REMOVE if self._update_follow_interval() else GLib.SOURCE_CONTINUE

        found = self.tracker.find_target(
            target_pid=self.target.pid if self.target.pid > 0 and not self.title_hint else None,
            title_hint=self.title_hint,
        )
        compositor_managed = bool(getattr(self.tracker, "compositor_manages_geometry", False))
        vis_attr = getattr(self.tracker, "compositor_manages_visibility", None)
        compositor_managed_visibility = compositor_managed if vis_attr is None else bool(vis_attr)
        if found is None or not found.visible:
            if self._last_visible:
                self._last_visible = False
                if not compositor_managed_visibility:
                    self.window.set_visible(False)
                if self._attached:
                    self.tracker.sync_overlay(self.window, self.target, False, title_hint=self.title_hint)
            self._sync_loop_playback_state()
            return GLib.SOURCE_REMOVE if self._update_follow_interval() else GLib.SOURCE_CONTINUE

        # Xlib can queue events during synchronous requests without another
        # readable-fd notification. Catch movement on the polling path too.
        if (
            self.phase == Phase.REVEALED and self._last_visible
            and isinstance(self.tracker, X11Tracker)
            and (found.x, found.y) != (self.target.x, self.target.y)
        ):
            self._begin_drag_quiet()
        self.target = found
        self._fully_covered = bool(found.fully_covered)
        # Fully covered: unmap the overlay outright. Shape-cutting alone leaves the
        # window mapped with ABOVE set, so any lag in the shape refresh (or a failed
        # cut) shows the animation on top of the covering app; hiding is deterministic.
        hide_for_occlusion = (
            self._fully_covered
            and not compositor_managed_visibility
            and self.phase == Phase.REVEALED
        )
        want_window_visible = not hide_for_occlusion
        if self._last_visible != want_window_visible:
            self._last_visible = want_window_visible
            if not compositor_managed_visibility:
                if want_window_visible and isinstance(self.tracker, X11Tracker):
                    # Place the unmapped surface first so it cannot flash at the
                    # old location. Recheck after mapping in case the WM moved it.
                    self._apply_target_rect(found)
                self.window.set_visible(want_window_visible)
                if want_window_visible:
                    self._reapply_input_region(force=True)
            if not want_window_visible and self._attached:
                self.tracker.sync_overlay(self.window, self.target, False, title_hint=self.title_hint)
        if want_window_visible:
            self._apply_target_rect(found)
        self._sync_loop_playback_state()
        return GLib.SOURCE_REMOVE if self._update_follow_interval() else GLib.SOURCE_CONTINUE

    def _on_intro_bus_message(self, _bus: Gst.Bus, msg: Gst.Message) -> None:
        mtype = msg.type
        if mtype == Gst.MessageType.EOS:
            GLib.idle_add(self._on_intro_eos, self.intro_bin)
        elif mtype == Gst.MessageType.ERROR:
            err, dbg = msg.parse_error()
            log(f"开屏播放出错：{err} ({dbg})")
            GLib.idle_add(self._recover_intro, self.intro_bin)
        elif _is_missing_video_decoder(msg):
            log("开屏没有可用的视频解码器")
            GLib.idle_add(self._recover_intro, self.intro_bin)

    @staticmethod
    def _set_bin_state(pipeline: Gst.Element, state: Gst.State, recover: Callable[[Gst.Element], bool]) -> None:
        if pipeline.set_state(state) == Gst.StateChangeReturn.FAILURE:
            GLib.idle_add(recover, pipeline)

    def _on_intro_eos(self, ended: Gst.Element) -> bool:
        if ended is not None and ended is self.intro_bin:
            self._finish_intro_into_loop()
        return GLib.SOURCE_REMOVE

    def _recover_intro(self, failed: Gst.Element) -> bool:
        if failed is None or failed is not self.intro_bin or self.phase in (Phase.ENDING, Phase.DONE):
            return GLib.SOURCE_REMOVE  # Already replaced, or closing anyway.
        ok, pos_ns = failed.query_position(Gst.Format.TIME)
        at_start = (pos_ns if ok and pos_ns >= 0 else self._intro_pos_ns) < Gst.SECOND
        if self.phase != Phase.INTRO or self._intro_software or not at_start:
            return self._finish_intro_into_loop()
        log("开屏改用软件解码重试")
        self._intro_software = True
        bus = failed.get_bus()
        if self._intro_bus_watch_id:
            bus.disconnect(self._intro_bus_watch_id)
            self._intro_bus_watch_id = 0
        bus.remove_signal_watch()
        failed.set_state(Gst.State.NULL)
        if self._first_frame_handler:
            self.intro_paintable.disconnect(self._first_frame_handler)
        self.intro_sink = Gst.ElementFactory.make("gtk4paintablesink", None)
        self.intro_paintable = self.intro_sink.get_property("paintable")
        self._first_frame_handler = self.intro_paintable.connect("invalidate-contents", self._on_first_frame)
        self.intro_picture.set_paintable(self.intro_paintable)
        self.intro_bin = self._build_intro_bin()
        self._set_bin_state(self.intro_bin, Gst.State.PLAYING, self._recover_intro)
        return GLib.SOURCE_REMOVE

    def _recover_loop(self, failed: Gst.Element) -> bool:
        if failed is None or failed is not self.loop_bin or self.phase in (Phase.ENDING, Phase.DONE):
            return GLib.SOURCE_REMOVE
        bus = failed.get_bus()
        if self._loop_bus_watch_id:
            bus.disconnect(self._loop_bus_watch_id)
            self._loop_bus_watch_id = 0
        bus.remove_signal_watch()
        failed.set_state(Gst.State.NULL)
        self.loop_bin = None
        self._loop_is_playing = False
        self._loop_seg_armed = False
        if self._loop_software:
            # Never leave an empty or frozen overlay behind: the intro (if still
            # running) ends with a fade-out, a revealed loop fades out now.
            log("循环背景无法播放，本次不再显示")
            self._supports_loop_background = False
            if self.phase == Phase.REVEALED and self.intro_gone:
                self.finish(fast=False)
            return GLib.SOURCE_REMOVE
        log("循环背景改用软件解码重试")
        self._loop_software = True
        self.loop_sink = Gst.ElementFactory.make("gtk4paintablesink", None)
        self.loop_paintable = self.loop_sink.get_property("paintable")
        self.loop_picture.set_paintable(self.loop_paintable)
        self.loop_bin = self._build_loop_bin()
        self._set_bin_state(self.loop_bin, Gst.State.PAUSED, self._recover_loop)
        self._sync_loop_playback_state()
        return GLib.SOURCE_REMOVE

    def _on_loop_bus_message(self, _bus: Gst.Bus, msg: Gst.Message) -> None:
        mtype = msg.type
        if mtype == Gst.MessageType.ASYNC_DONE and not self._loop_seg_armed and self.loop_bin is not None:
            self._loop_seg_armed = True
            self.loop_bin.seek(
                1.0,
                Gst.Format.TIME,
                Gst.SeekFlags.FLUSH | Gst.SeekFlags.SEGMENT,
                Gst.SeekType.SET,
                0,
                Gst.SeekType.NONE,
                0,
            )
        elif mtype == Gst.MessageType.SEGMENT_DONE and self.loop_bin is not None and self.phase != Phase.DONE:
            ok = self.loop_bin.seek(
                1.0,
                Gst.Format.TIME,
                Gst.SeekFlags.SEGMENT,
                Gst.SeekType.SET,
                0,
                Gst.SeekType.NONE,
                0,
            )
            if not ok:
                self.loop_bin.seek_simple(
                    Gst.Format.TIME, Gst.SeekFlags.FLUSH | Gst.SeekFlags.KEY_UNIT, 0
                )
        elif mtype == Gst.MessageType.EOS and self.loop_bin is not None and self.phase != Phase.DONE:
            self.loop_bin.seek_simple(
                Gst.Format.TIME,
                Gst.SeekFlags.FLUSH | Gst.SeekFlags.KEY_UNIT | Gst.SeekFlags.SEGMENT,
                0,
            )
        elif mtype == Gst.MessageType.ERROR:
            err, dbg = msg.parse_error()
            log(f"循环背景播放出错：{err} ({dbg})")
            GLib.idle_add(self._recover_loop, self.loop_bin)
        elif _is_missing_video_decoder(msg):
            log("循环背景没有可用的视频解码器")
            GLib.idle_add(self._recover_loop, self.loop_bin)

    def _poll_playback(self) -> bool:
        if self.phase == Phase.DONE:
            self._pos_timer_id = 0
            return GLib.SOURCE_REMOVE
        if self.paused or self.intro_gone or self.intro_bin is None:
            return GLib.SOURCE_CONTINUE

        ok, pos_ns = self.intro_bin.query_position(Gst.Format.TIME)
        if not ok or pos_ns < 0:
            return GLib.SOURCE_CONTINUE
        self._intro_pos_ns = pos_ns
        t = pos_ns / float(Gst.SECOND)

        if self.phase == Phase.INTRO and t >= self.config.fade_start_seconds:
            self.reveal(quick=False)
        if self.config.show_subtitles and self.config.subtitles:
            self._update_subtitle(t)
        return GLib.SOURCE_CONTINUE

    def _update_subtitle(self, t: float) -> None:
        if self.phase not in (Phase.INTRO, Phase.REVEALED) or not self.config.show_subtitles:
            return
        fade = max(0.01, self.config.subtitle_fade_seconds)
        idx = -1
        for i, sub in enumerate(self.config.subtitles):
            if sub.start <= t <= sub.end:
                idx = i
                break
        if idx < 0:
            if self.current_sub >= 0 and self.sub_view.alpha > 0:
                log(f"字幕 {self.current_sub + 1} 消失，视频时间 {t:.3f}s")
            self.sub_view.set_alpha(0.0)
            return
        sub = self.config.subtitles[idx]
        if idx != self.current_sub:
            self.current_sub = idx
            self.sub_view.width_ratio = self.config.subtitle_width_ratio
            self.sub_view.set_text(sub.text)
            log(f"字幕 {idx + 1} 出现，视频时间 {t:.3f}s")
        alpha = min(1.0, (t - sub.start) / fade, (sub.end - t) / fade)
        self.sub_view.set_alpha(max(0.0, alpha))

    def _hide_subtitles(self) -> None:
        if self.sub_view.alpha <= 0.001:
            return
        start_a = self.sub_view.alpha
        t0 = time.monotonic()

        def step() -> bool:
            if self.phase == Phase.DONE:
                return GLib.SOURCE_REMOVE
            k = min(1.0, (time.monotonic() - t0) / 0.4)
            self.sub_view.set_alpha(start_a * (1.0 - k))
            return GLib.SOURCE_CONTINUE if k < 1.0 else GLib.SOURCE_REMOVE

        GLib.timeout_add(16, step)

    def _finish_intro_into_loop(self) -> bool:
        if self.phase == Phase.DONE or self.intro_gone:
            return False
        self.intro_gone = True
        self.in_loop_audio = True
        self._hide_subtitles()
        if self.phase == Phase.INTRO:
            self.reveal(quick=False)
        elif self.phase == Phase.REVEALED and not self._supports_loop_background:
            self.finish(fast=False)  # The loop failed while the intro tail was showing.

        # Ensure loop playback is rolling underneath (when visible & uncovered) before crossfading intro out
        self._sync_loop_playback_state()
        self._ramp_volume(0.0, 0.3)
        self._fade_out_intro_picture(0.25)
        if self._pos_timer_id:
            GLib.source_remove(self._pos_timer_id)
            self._pos_timer_id = 0
        return False

    def _fade_out_intro_picture(self, duration: float) -> None:
        if self.intro_picture is None:
            return
        if self._intro_fade_timer_id:
            GLib.source_remove(self._intro_fade_timer_id)
        t0 = time.monotonic()
        start_op = self.intro_picture.get_opacity()

        def step() -> bool:
            if self.phase == Phase.DONE or self.intro_picture is None:
                self._intro_fade_timer_id = 0
                return GLib.SOURCE_REMOVE
            k = min(1.0, (time.monotonic() - t0) / max(0.01, duration))
            eased = 0.5 - 0.5 * math.cos(math.pi * k)
            self.intro_picture.set_opacity(start_op * (1.0 - eased))
            if k >= 1.0:
                self._intro_fade_timer_id = 0
                self._dispose_intro_bin()
                return GLib.SOURCE_REMOVE
            return GLib.SOURCE_CONTINUE

        self._intro_fade_timer_id = GLib.timeout_add(16, step)

    def _dispose_intro_bin(self) -> None:
        if self._first_frame_handler:
            self.intro_paintable.disconnect(self._first_frame_handler)
            self._first_frame_handler = 0
        if self.intro_picture is not None:
            self.intro_picture.set_visible(False)
            self.video_frame.remove_overlay(self.intro_picture)
            self.intro_picture = None
        if self.intro_bin is not None:
            bus = self.intro_bin.get_bus()
            if self._intro_bus_watch_id:
                bus.disconnect(self._intro_bus_watch_id)
                self._intro_bus_watch_id = 0
            bus.remove_signal_watch()
            self.intro_bin.set_state(Gst.State.NULL)
            self.intro_bin = None
        self.intro_paintable = None
        self.intro_sink = None

    def reveal(self, quick: bool = False) -> None:
        if self.phase != Phase.INTRO:
            return
        self.phase = Phase.REVEALED
        self._set_click_through(True)
        self.video_frame.remove_css_class("agba-intro-bg")
        self.skip_button.set_visible(False)
        if not self._supports_loop_background or not self.config.loop_background:
            if not self._supports_loop_background:
                log("进入循环帧，当前环境不支持常驻循环背景，淡出")
            else:
                log("进入循环帧，循环背景已关，淡出")
            self.finish(fast=False)
            return
        log("进入循环帧，透出界面")
        dur = 0.9 if quick else self.config.fade_duration_seconds
        self._ramp_video_alpha(self.config.residual_alpha, dur)

    def skip_intro(self) -> None:
        if self.phase != Phase.INTRO:
            return
        log("点了跳过开屏")
        if not self._supports_loop_background or not self.config.loop_background:
            self.finish(fast=True)
            return
        self._hide_subtitles()
        self.intro_gone = True
        self.in_loop_audio = True
        # Keep intro_bin playing during the 0.9s crossfade so picture and sound ramp
        # down smoothly. An X11 drag ends the picture fade early (_begin_drag_quiet).
        self._fade_out_intro_picture(0.9)
        self._ramp_volume(0.0, 0.9)
        self.reveal(quick=True)
        self._sync_loop_playback_state()
        if self._pos_timer_id:
            GLib.source_remove(self._pos_timer_id)
            self._pos_timer_id = 0

    def set_paused(self, paused: bool) -> None:
        if self.phase != Phase.REVEALED or paused == self.paused:
            return
        self.paused = paused
        if paused:
            if not self.intro_gone and self.intro_bin is not None:
                self.intro_bin.set_state(Gst.State.PAUSED)
            else:
                self._sync_loop_playback_state()
            log("暂停循环背景")
        else:
            if not self.intro_gone and self.intro_bin is not None:
                self.intro_bin.set_state(Gst.State.PLAYING)
            else:
                self._sync_loop_playback_state()
            log("继续播放循环背景")

    def apply(self, config: Config) -> None:
        self.config = config
        if self.phase in (Phase.ENDING, Phase.DONE):
            return
        if self.phase == Phase.REVEALED and self._alpha_timer_id == 0:
            self._current_alpha = config.residual_alpha
            self.video_frame.set_opacity(self._current_alpha)
        if not self.in_loop_audio and self.intro_bin is not None:
            if self._vol_timer_id:
                GLib.source_remove(self._vol_timer_id)
                self._vol_timer_id = 0
            self._current_volume = float(config.intro_volume)
            self.intro_bin.set_property("volume", self._current_volume)

    def set_sleeping(self, sleeping: bool) -> None:
        self._sleeping = sleeping
        self._sync_loop_playback_state()
        if not sleeping and self.phase != Phase.DONE:
            self._follow_tick()
        else:
            self._update_follow_interval()

    def _ramp_video_alpha(self, target: float, seconds: float, then: Callable[[], None] | None = None) -> None:
        if self._alpha_timer_id:
            GLib.source_remove(self._alpha_timer_id)
            self._alpha_timer_id = 0
        start = self._current_alpha
        dur = max(0.01, seconds)
        t0 = time.monotonic()

        def step() -> bool:
            if self.phase == Phase.DONE:
                self._alpha_timer_id = 0
                return GLib.SOURCE_REMOVE
            k = min(1.0, (time.monotonic() - t0) / dur)
            eased = 0.5 - 0.5 * math.cos(math.pi * k)
            self._current_alpha = start + (target - start) * eased
            self.video_frame.set_opacity(self._current_alpha)
            if k >= 1.0:
                self._alpha_timer_id = 0
                if then:
                    then()
                return GLib.SOURCE_REMOVE
            return GLib.SOURCE_CONTINUE

        self._alpha_timer_id = GLib.timeout_add(16, step)

    def _ramp_volume(self, target: float, seconds: float) -> None:
        if self.intro_bin is None:
            return
        if self._vol_timer_id:
            GLib.source_remove(self._vol_timer_id)
            self._vol_timer_id = 0
        start = float(self.intro_bin.get_property("volume"))
        dur = max(0.01, seconds)
        t0 = time.monotonic()

        def step() -> bool:
            if self.phase == Phase.DONE or self.intro_bin is None:
                self._vol_timer_id = 0
                return GLib.SOURCE_REMOVE
            k = min(1.0, (time.monotonic() - t0) / dur)
            val = max(0.0, start + (target - start) * k)
            self._current_volume = val
            self.intro_bin.set_property("volume", val)
            if k >= 1.0:
                self._vol_timer_id = 0
                return GLib.SOURCE_REMOVE
            return GLib.SOURCE_CONTINUE

        self._vol_timer_id = GLib.timeout_add(33, step)

    def finish(self, fast: bool) -> None:
        if self.phase in (Phase.ENDING, Phase.DONE):
            return
        self.phase = Phase.ENDING
        self._set_click_through(True)
        self.skip_button.set_visible(False)
        self._hide_subtitles()
        dur = 0.4 if fast else 1.2
        log("关闭（跳过）" if fast else "淡出")
        self._ramp_volume(0.0, dur)
        self._ramp_video_alpha(0.0, dur, then=self.teardown)

    def teardown(self) -> None:
        if self.phase == Phase.DONE:
            return
        self.phase = Phase.DONE
        for tid_attr in ("_follow_timer_id", "_pos_timer_id", "_alpha_timer_id", "_intro_fade_timer_id", "_vol_timer_id", "_drag_quiet_timer_id"):
            tid = getattr(self, tid_attr)
            if tid:
                GLib.source_remove(tid)
                setattr(self, tid_attr, 0)

        self._dispose_intro_bin()
        unwatch = getattr(self.tracker, "unwatch_window_geometry", None)
        if callable(unwatch):
            unwatch(self._on_target_configure)
        sub_reappear = getattr(self.tracker, "subscribe_extension_reappeared", None)
        if callable(sub_reappear):
            sub_reappear(None)
        if self.loop_bin is not None:
            bus = self.loop_bin.get_bus()
            if self._loop_bus_watch_id:
                bus.disconnect(self._loop_bus_watch_id)
                self._loop_bus_watch_id = 0
            bus.remove_signal_watch()
            self.loop_bin.set_state(Gst.State.NULL)
            self.loop_bin = None
        self._loop_is_playing = False

        self._connected_surface = None
        try:
            self.tracker.detach_overlay(self.window)
        except Exception:
            pass
        try:
            self.window.close()
        except Exception:
            pass
        log("播放结束")
        self.on_done(self)

    @property
    def playing(self) -> bool:
        return self.phase in (Phase.INTRO, Phase.REVEALED)

    @property
    def can_pause(self) -> bool:
        return self.phase == Phase.REVEALED
