// GNOME Shell 45–50 companion extension for Antigravity Boot Animation (Linux).
// Tracks Antigravity window geometry & stacking without modifying Antigravity itself.
// Copyright (C) 2026 wynneceles
// Licensed under the GNU General Public License v3.

import GLib from 'gi://GLib';
import Gio from 'gi://Gio';
import Clutter from 'gi://Clutter';
import Meta from 'gi://Meta';

import * as Main from 'resource:///org/gnome/shell/ui/main.js';
import {Extension} from 'resource:///org/gnome/shell/extensions/extension.js';

const BUS_NAME = 'io.github.wynneceles.AntigravityBootAnimation.GnomeHelper';
const OBJ_PATH = '/io/github/wynneceles/AntigravityBootAnimation/GnomeHelper';
const OVERLAY_DEFAULT_TITLE = 'AntigravityBootAnimationOverlay';

const IFACE_XML = `
<node>
  <interface name="${BUS_NAME}">
    <method name="BindX11">
      <arg type="u" name="overlay" direction="in"/>
      <arg type="u" name="target" direction="in"/>
      <arg type="i" name="pid" direction="in"/>
      <arg type="i" name="left" direction="in"/>
      <arg type="i" name="top" direction="in"/>
      <arg type="i" name="width" direction="in"/>
      <arg type="i" name="height" direction="in"/>
      <arg type="b" name="bound" direction="out"/>
    </method>
    <method name="ReleaseX11">
      <arg type="u" name="overlay" direction="in"/>
    </method>
    <signal name="X11Released">
      <arg type="u" name="overlay"/>
    </signal>
    <method name="Ping">
      <arg type="b" name="ok" direction="out"/>
    </method>
    <method name="GetTarget">
      <arg type="i" name="pid" direction="in"/>
      <arg type="s" name="titleHint" direction="in"/>
      <arg type="s" name="jsonResult" direction="out"/>
    </method>
    <method name="AttachOverlay">
      <arg type="i" name="overlayPid" direction="in"/>
      <arg type="s" name="overlayTitle" direction="in"/>
      <arg type="i" name="targetPid" direction="in"/>
      <arg type="s" name="titleHint" direction="in"/>
    </method>
    <method name="SyncOverlay">
      <arg type="s" name="overlayTitle" direction="in"/>
      <arg type="i" name="targetPid" direction="in"/>
      <arg type="s" name="titleHint" direction="in"/>
      <arg type="b" name="visible" direction="in"/>
    </method>
    <method name="DetachOverlay">
      <arg type="s" name="overlayTitle" direction="in"/>
    </method>
    <method name="GetOverlayState">
      <arg type="s" name="jsonResult" direction="out"/>
    </method>
    <signal name="TargetAppeared">
      <arg type="s" name="jsonResult"/>
    </signal>
  </interface>
</node>
`;

function isMaximized(win) {
    if (!win)
        return false;
    if (typeof win.is_maximized === 'function')
        return win.is_maximized();
    if (typeof win.get_maximized === 'function')
        return win.get_maximized() !== 0;
    return Boolean(win.maximized_horizontally && win.maximized_vertically);
}

function unmaximizeWindow(win) {
    if (!win || typeof win.unmaximize !== 'function')
        return;
    if (win.unmaximize.length >= 1 && Meta.MaximizeFlags?.BOTH !== undefined) {
        win.unmaximize(Meta.MaximizeFlags.BOTH);
        return;
    }
    try {
        win.unmaximize();
    } catch (_e) {
        if (Meta.MaximizeFlags?.BOTH !== undefined)
            win.unmaximize(Meta.MaximizeFlags.BOTH);
    }
}

function rectsIntersect(a, b) {
    return a.x < b.x + b.width &&
        a.x + a.width > b.x &&
        a.y < b.y + b.height &&
        a.y + a.height > b.y;
}

function rectContains(outer, inner) {
    return outer.x <= inner.x &&
        outer.y <= inner.y &&
        outer.x + outer.width >= inner.x + inner.width &&
        outer.y + outer.height >= inner.y + inner.height;
}

export default class AntigravityBootHelperExtension extends Extension {
    enable() {
        this._dbusImpl = null;
        this._busOwnerId = 0;
        this._displaySignals = [];
        this._wmSignals = [];
        this._overviewSignals = [];
        this._targetSignals = [];
        this._overlaySignals = [];
        this._trackedTarget = null;
        this._trackedOverlay = null;
        this._overlayPid = 0;
        this._overlayTitle = OVERLAY_DEFAULT_TITLE;
        this._targetPid = 0;
        this._titleHint = '';
        this._desiredVisible = false;
        this._syncIdleId = 0;
        this._syncing = false;
        this._origIsSkipTaskbar = null;
        this._senderPids = new Map();
        this._overlaySender = null;
        this._dbusConn = null;
        this._nameOwnerSubId = 0;

        this._x11 = null;
        this._pendingX11 = new Map();
        this._exportDbus();
        if (Meta.is_wayland_compositor()) {
            this._installSkipTaskbarPatch();
            this._connectGlobalSignals();
        }
    }

    disable() {
        this._pendingX11.clear();
        this._releaseX11();
        if (this._syncIdleId) {
            GLib.source_remove(this._syncIdleId);
            this._syncIdleId = 0;
        }
        this._disconnectTarget();
        this._disconnectOverlay();

        for (const id of this._displaySignals)
            global.display.disconnect(id);
        this._displaySignals = [];

        for (const id of this._wmSignals)
            global.window_manager.disconnect(id);
        this._wmSignals = [];

        for (const id of this._overviewSignals)
            Main.overview.disconnect(id);
        this._overviewSignals = [];

        if (Meta.is_wayland_compositor())
            this._restoreSkipTaskbarPatch();

        if (this._nameOwnerSubId && this._dbusConn) {
            try {
                this._dbusConn.signal_unsubscribe(this._nameOwnerSubId);
            } catch (_e) {
            }
        }
        this._nameOwnerSubId = 0;
        this._dbusConn = null;
        this._senderPids.clear();
        this._overlayPid = 0;
        this._overlaySender = null;
        this._targetPid = 0;
        this._titleHint = '';
        this._desiredVisible = false;

        if (this._dbusImpl) {
            this._dbusImpl.unexport();
            this._dbusImpl = null;
        }
        if (this._busOwnerId) {
            Gio.bus_unown_name(this._busOwnerId);
            this._busOwnerId = 0;
        }
    }

    _installSkipTaskbarPatch() {
        if (this._origIsSkipTaskbar)
            return;
        const orig = Meta.Window.prototype.is_skip_taskbar;
        if (typeof orig !== 'function')
            return;
        this._origIsSkipTaskbar = orig;
        Meta.Window.prototype.is_skip_taskbar = function () {
            if (this._agbaSkipTaskbar)
                return true;
            return orig.call(this);
        };
    }

    _restoreSkipTaskbarPatch() {
        if (this._origIsSkipTaskbar) {
            Meta.Window.prototype.is_skip_taskbar = this._origIsSkipTaskbar;
            this._origIsSkipTaskbar = null;
        }
        for (const actor of global.get_window_actors()) {
            const win = actor.get_meta_window?.();
            if (win && win._agbaSkipTaskbar)
                delete win._agbaSkipTaskbar;
        }
    }

    _exportDbus() {
        this._dbusImpl = Gio.DBusExportedObject.wrapJSObject(IFACE_XML, this);
        this._busOwnerId = Gio.bus_own_name(
            Gio.BusType.SESSION,
            BUS_NAME,
            Gio.BusNameOwnerFlags.NONE,
            connection => {
                this._dbusConn = connection;
                if (this._dbusImpl)
                    this._dbusImpl.export(connection, OBJ_PATH);
                if (!this._nameOwnerSubId) {
                    this._nameOwnerSubId = connection.signal_subscribe(
                        'org.freedesktop.DBus',
                        'org.freedesktop.DBus',
                        'NameOwnerChanged',
                        '/org/freedesktop/DBus',
                        null,
                        Gio.DBusSignalFlags.NONE,
                        (_conn, _sender, _path, _iface, _signal, params) => {
                            const [name, _oldOwner, newOwner] = params.deepUnpack();
                            if (newOwner !== '')
                                return;
                            this._senderPids.delete(name);
                            this._pendingX11.delete(name);
                            if (this._x11?.sender === name)
                                this._releaseX11();
                            if (this._overlaySender && name === this._overlaySender) {
                                this._disconnectTarget();
                                this._disconnectOverlay();
                                this._overlayPid = 0;
                                this._overlaySender = null;
                                this._targetPid = 0;
                                this._titleHint = '';
                                this._desiredVisible = false;
                            }
                        }
                    );
                }
            },
            null,
            null
        );
    }

    _connectGlobalSignals() {
        this._displaySignals.push(
            global.display.connect('window-created', (_disp, win) => {
                if (win && this._isAntigravityWindow(win))
                    this._emitTargetAppeared(win);
                this._scheduleSync();
            }),
            global.display.connect('restacked', () => this._scheduleSync()),
            global.display.connect('notify::focus-window', () => this._scheduleSync())
        );
        this._wmSignals.push(
            global.window_manager.connect_after('map', (_wm, actor) => {
                const win = actor?.get_meta_window?.();
                if (!win)
                    return;
                const title = win.get_title() || '';
                if (this._overlayPid > 0 && win.get_pid() === this._overlayPid && title === OVERLAY_DEFAULT_TITLE) {
                    this._attachOverlayWindow(win);
                    this._syncOverlayNow();
                    return;
                }
                if (this._isAntigravityWindow(win)) {
                    this._emitTargetAppeared(win);
                    this._scheduleSync();
                }
            })
        );
        this._overviewSignals.push(
            Main.overview.connect('showing', () => this._syncOverlayNow()),
            Main.overview.connect('hiding', () => this._syncOverlayNow())
        );
    }

    _emitTargetAppeared(win) {
        if (!this._dbusImpl || !this._isNormalAppWindow(win))
            return;
        const rect = win.get_frame_rect();
        if (rect.width < 200 || rect.height < 160)
            return;
        const payload = JSON.stringify({
            found: true,
            id: String(win.get_id()),
            pid: win.get_pid(),
            x: rect.x,
            y: rect.y,
            width: rect.width,
            height: rect.height,
            maximized: isMaximized(win),
            visible: true,
            coveredByOther: false,
            fullyCovered: false,
        });
        try {
            this._dbusImpl.emit_signal('TargetAppeared', GLib.Variant.new('(s)', [payload]));
        } catch (_e) {
        }
    }

    _scheduleSync() {
        if (this._syncIdleId)
            return;
        this._syncIdleId = GLib.idle_add(GLib.PRIORITY_DEFAULT_IDLE, () => {
            this._syncIdleId = 0;
            this._syncOverlayNow();
            return GLib.SOURCE_REMOVE;
        });
    }

    _disconnectTarget() {
        if (this._trackedTarget) {
            for (const id of this._targetSignals)
                this._trackedTarget.disconnect(id);
            this._trackedTarget = null;
        }
        this._targetSignals = [];
    }

    _disconnectOverlay() {
        if (this._trackedOverlay) {
            for (const id of this._overlaySignals)
                this._trackedOverlay.disconnect(id);
            if (this._trackedOverlay._agbaSkipTaskbar)
                delete this._trackedOverlay._agbaSkipTaskbar;
            try {
                const overlayActor = this._trackedOverlay.get_compositor_private?.();
                if (overlayActor && !overlayActor.visible)
                    overlayActor.show();
            } catch (_e) {
            }
            try {
                this._trackedOverlay.unmake_above();
            } catch (_e) {
            }
            this._trackedOverlay = null;
        }
        this._overlaySignals = [];
    }

    _isNormalAppWindow(win) {
        if (!win)
            return false;
        const wt = win.get_window_type();
        return wt === Meta.WindowType.NORMAL || wt === Meta.WindowType.DIALOG;
    }

    _isOwnAppWindow(win) {
        if (!win)
            return false;
        const title = win.get_title() || '';
        if (title === OVERLAY_DEFAULT_TITLE || title === this._overlayTitle)
            return true;
        const wmClass = (win.get_wm_class() || '').toLowerCase();
        if (wmClass.includes('boot-animation') ||
            wmClass.includes('antigravitybootanimation') ||
            wmClass.includes('wynneceles'))
            return true;
        if (this._overlayPid > 0 && win.get_pid() === this._overlayPid)
            return true;
        return false;
    }

    _isAntigravityWindow(win) {
        if (!win || !this._isNormalAppWindow(win) || this._isOwnAppWindow(win))
            return false;
        const wmClass = (win.get_wm_class() || '').toLowerCase();
        return wmClass.includes('antigravity');
    }

    _findOverlayWindow() {
        if (this._overlayPid <= 0)
            return null;
        for (const actor of global.get_window_actors()) {
            const win = actor.get_meta_window?.();
            if (!win)
                continue;
            const title = win.get_title() || '';
            if (title === OVERLAY_DEFAULT_TITLE && win.get_pid() === this._overlayPid)
                return win;
        }
        return null;
    }

    _findTargetInfo(pid, titleHint) {
        const actors = global.get_window_actors();
        const activeWs = global.workspace_manager.get_active_workspace();
        let best = null;
        let bestArea = 0;
        let bestIdx = -1;

        for (let i = 0; i < actors.length; i++) {
            const actor = actors[i];
            const win = actor.get_meta_window?.();
            if (!this._isAntigravityWindow(win))
                continue;
            if (win.minimized || !actor.visible)
                continue;
            if (!win.located_on_workspace(activeWs))
                continue;
            if (pid > 0 && win.get_pid() !== pid)
                continue;
            const title = win.get_title() || '';
            if (titleHint && !title.toLowerCase().includes(titleHint.toLowerCase()))
                continue;

            const rect = win.get_frame_rect();
            if (rect.width < 200 || rect.height < 160)
                continue;
            const area = rect.width * rect.height;
            if (area > bestArea) {
                bestArea = area;
                best = { win, actor, rect, wid: String(win.get_id()) };
                bestIdx = i;
            }
        }

        if (!best)
            return null;

        let coveredByOther = false;
        let fullyCovered = false;
        const targetPid = best.win.get_pid();

        for (let i = bestIdx + 1; i < actors.length; i++) {
            const actor = actors[i];
            const win = actor.get_meta_window?.();
            if (!win || !actor.visible || win.minimized)
                continue;
            if (!this._isNormalAppWindow(win))
                continue;
            const title = win.get_title() || '';
            if (title === this._overlayTitle)
                continue;
            if (win.is_skip_taskbar())
                continue;
            if (win.get_pid() === targetPid)
                continue;
            if (!win.located_on_workspace(activeWs))
                continue;
            const oRect = win.get_frame_rect();
            if (rectsIntersect(best.rect, oRect)) {
                coveredByOther = true;
                if (rectContains(oRect, best.rect))
                    fullyCovered = true;
            }
        }

        return {
            ...best,
            coveredByOther,
            fullyCovered,
            maximized: isMaximized(best.win),
        };
    }

    _attachTargetWindow(win) {
        if (this._trackedTarget === win)
            return;
        this._disconnectTarget();
        this._trackedTarget = win;
        this._targetSignals.push(
            win.connect('position-changed', () => this._syncOverlayNow()),
            win.connect('size-changed', () => this._syncOverlayNow()),
            win.connect('notify::minimized', () => this._syncOverlayNow()),
            win.connect('workspace-changed', () => this._syncOverlayNow()),
            win.connect('raised', () => this._syncOverlayNow()),
            win.connect('unmanaged', () => {
                this._disconnectTarget();
                this._scheduleSync();
            })
        );
    }

    _attachOverlayWindow(win) {
        if (this._trackedOverlay === win)
            return;
        this._disconnectOverlay();
        this._trackedOverlay = win;
        win._agbaSkipTaskbar = true;
        this._overlaySignals.push(
            win.connect('position-changed', () => {
                if (!this._syncing)
                    this._scheduleSync();
            }),
            win.connect('size-changed', () => {
                if (!this._syncing)
                    this._scheduleSync();
            }),
            win.connect('unmanaged', () => {
                this._disconnectOverlay();
            })
        );
    }

    _syncOverlayNow() {
        if (this._syncing)
            return;
        this._syncing = true;
        try {
            const overlayWin = this._trackedOverlay || this._findOverlayWindow();
            if (overlayWin)
                this._attachOverlayWindow(overlayWin);
            if (!overlayWin)
                return;

            const info = this._findTargetInfo(this._targetPid, this._titleHint);
            const overlayActor = overlayWin.get_compositor_private?.();

            if (!info || !this._desiredVisible || Main.overview.visible) {
                if (overlayActor)
                    overlayActor.hide();
                if (overlayWin.above)
                    overlayWin.unmake_above();
                return;
            }

            this._attachTargetWindow(info.win);

            const targetWs = info.win.get_workspace();
            if (targetWs && !overlayWin.located_on_workspace(targetWs))
                overlayWin.change_workspace(targetWs);

            if (isMaximized(overlayWin) && !info.maximized)
                unmaximizeWindow(overlayWin);

            const oRect = overlayWin.get_frame_rect();
            if (oRect.x !== info.rect.x || oRect.y !== info.rect.y ||
                oRect.width !== info.rect.width || oRect.height !== info.rect.height) {
                overlayWin.move_resize_frame(true, info.rect.x, info.rect.y, info.rect.width, info.rect.height);
            }

            const targetFocused = info.win.has_focus();
            const keepAbove = targetFocused || !info.coveredByOther;

            if (!keepAbove && info.fullyCovered) {
                if (overlayActor)
                    overlayActor.hide();
                if (overlayWin.above)
                    overlayWin.unmake_above();
                return;
            }

            if (overlayActor && !overlayActor.visible)
                overlayActor.show();

            const parent = overlayActor?.get_parent?.();
            if (keepAbove) {
                if (!overlayWin.above)
                    overlayWin.make_above();
                if (parent && info.actor?.get_parent?.() === parent &&
                    overlayActor.get_previous_sibling?.() !== info.actor)
                    parent.set_child_above_sibling(overlayActor, info.actor);
            } else {
                if (overlayWin.above)
                    overlayWin.unmake_above();
                if (parent && info.actor?.get_parent?.() === parent &&
                    overlayActor.get_previous_sibling?.() !== info.actor)
                    parent.set_child_above_sibling(overlayActor, info.actor);
            }
        } catch (_e) {
        } finally {
            this._syncing = false;
        }
    }

    _resolveCallerPid(invocation, callback) {
        const sender = invocation.get_sender();
        if (!sender) {
            callback(0);
            return;
        }
        if (this._senderPids.has(sender)) {
            callback(this._senderPids.get(sender));
            return;
        }
        const conn = invocation.get_connection();
        conn.call(
            'org.freedesktop.DBus',
            '/org/freedesktop/DBus',
            'org.freedesktop.DBus',
            'GetConnectionUnixProcessID',
            new GLib.Variant('(s)', [sender]),
            new GLib.VariantType('(u)'),
            Gio.DBusCallFlags.NONE,
            500,
            null,
            (bus, res) => {
                if (!this._dbusImpl) {
                    invocation.return_dbus_error('org.freedesktop.DBus.Error.Failed', 'Extension disabled');
                    return;
                }
                let pid = 0;
                try {
                    pid = bus.call_finish(res).deepUnpack()[0];
                } catch (_e) {
                    pid = 0;
                }
                if (pid > 0)
                    this._senderPids.set(sender, pid);
                callback(pid);
            }
        );
    }

    _layoutX11(dst) {
        const {clone, bounds: {left, top, width, height}} = this._x11;
        const rect = dst.frame_rect_to_client_rect(dst.get_frame_rect());
        const buffer = dst.get_buffer_rect();
        clone.set_position(rect.x - buffer.x + left, rect.y - buffer.y + top);
        clone.set_size(Math.max(0, Math.min(width, rect.width - left)),
            Math.max(0, Math.min(height, rect.height - top)));
    }

    _releaseX11(destroyed = null) {
        const layer = this._x11;
        if (!layer)
            return;
        this._x11 = null;
        for (const [obj, id] of layer.signals)
            obj.disconnect(id);
        layer.clone.destroy();
        if (layer.source !== destroyed && layer.source.get_parent())
            layer.source.opacity = layer.opacity;
        if (destroyed)
            this._dbusImpl?.emit_signal('X11Released', new GLib.Variant('(u)', [layer.xid]));
    }

    ReleaseX11Async([xid], invocation) {
        const sender = invocation.get_sender();
        if (this._pendingX11.get(sender)?.xid === xid)
            this._pendingX11.delete(sender);
        if (this._x11?.sender === sender && this._x11.xid === xid)
            this._releaseX11();
        invocation.return_value(null);
    }

    BindX11Async([xid, target, pid, left, top, width, height], invocation) {
        const sender = invocation.get_sender();
        // A release or remap can overtake the asynchronous PID lookup.
        this._pendingX11.set(sender, {xid, invocation});
        this._resolveCallerPid(invocation, caller => {
            const reply = ok => invocation.return_value(new GLib.Variant('(b)', [ok]));
            if (this._pendingX11.get(sender)?.invocation !== invocation)
                return reply(false);
            this._pendingX11.delete(sender);
            if (Meta.is_wayland_compositor() || !this._isAuthorizedCallerPid(caller) ||
                (this._x11 && this._x11.sender !== sender))
                return reply(false);
            try {
                // Mutter's get_id() is a stable sequence, not the X11 client ID.
                const windows = global.get_window_actors().map(a => a.get_meta_window());
                const lookup = id => windows.find(w => w?.get_description() === `0x${id.toString(16)}`);
                const src = lookup(xid);
                const dst = lookup(target);
                if (!src?.is_override_redirect() || src.get_pid() !== caller ||
                    src.get_title() !== OVERLAY_DEFAULT_TITLE || !this._isAntigravityWindow(dst) ||
                    pid <= 0 || dst.get_pid() !== pid || left < 0 || top < 0 || width <= 0 || height <= 0)
                    return reply(false);
                const source = src.get_compositor_private();
                const parent = dst.get_compositor_private();
                const client = dst.frame_rect_to_client_rect(dst.get_frame_rect());
                if (!source || !parent || left + width > client.width || top + height > client.height)
                    return reply(false);

                if (this._x11?.source !== source || this._x11.parent !== parent) {
                    this._releaseX11();
                    const clone = new Clutter.Clone({source, reactive: false, clip_to_allocation: true});
                    const signals = [];
                    this._x11 = {sender, xid, source, parent, clone, signals, opacity: source.opacity};
                    parent.add_child(clone);
                    source.opacity = 0;
                    signals.push([dst, dst.connect('size-changed', () => this._layoutX11(dst))]);
                    for (const actor of [source, parent])
                        signals.push([actor, actor.connect('destroy', () => this._releaseX11(actor))]);
                }
                this._x11.bounds = {left, top, width, height};
                this._layoutX11(dst);
                reply(true);
            } catch (e) {
                this._releaseX11();
                console.warn(`Antigravity X11 layer: ${e}`);
                reply(false);
            }
        });
    }

    Ping() {
        return true;
    }

    GetTarget(pid, titleHint) {
        const info = this._findTargetInfo(pid, titleHint);
        if (!info)
            return JSON.stringify({ found: false });
        return JSON.stringify({
            found: true,
            id: info.wid,
            pid: info.win.get_pid(),
            x: info.rect.x,
            y: info.rect.y,
            width: info.rect.width,
            height: info.rect.height,
            maximized: info.maximized,
            visible: true,
            coveredByOther: info.coveredByOther,
            fullyCovered: info.fullyCovered,
        });
    }

    _isAuthorizedCallerPid(pid) {
        if (!pid || pid <= 0)
            return false;
        try {
            const [ok, bytes] = GLib.file_get_contents(`/proc/${pid}/cmdline`);
            if (!ok || !bytes || bytes.length === 0)
                return false;
            const cmdline = new TextDecoder('utf-8').decode(bytes).replace(/\0/g, ' ').toLowerCase();
            return (
                cmdline.includes('antigravity-boot-animation') ||
                cmdline.includes('antigravity/linux/src/main.py') ||
                cmdline.includes('antigravity/linux/tests/')
            );
        } catch (_e) {
            return false;
        }
    }

    AttachOverlayAsync([overlayPid, overlayTitle, targetPid, titleHint], invocation) {
        if (!Meta.is_wayland_compositor()) {
            invocation.return_dbus_error('org.freedesktop.DBus.Error.NotSupported', 'Wayland only');
            return;
        }
        this._resolveCallerPid(invocation, callerPid => {
            if (!this._dbusImpl) {
                invocation.return_dbus_error('org.freedesktop.DBus.Error.Failed', 'Extension disabled');
                return;
            }
            if (callerPid <= 0) {
                invocation.return_dbus_error('org.freedesktop.DBus.Error.AccessDenied', 'Cannot verify caller PID');
                return;
            }
            if (!this._isAuthorizedCallerPid(callerPid)) {
                invocation.return_dbus_error('org.freedesktop.DBus.Error.AccessDenied', 'Unauthorized caller process');
                return;
            }
            if (overlayPid > 0 && overlayPid !== callerPid) {
                invocation.return_dbus_error('org.freedesktop.DBus.Error.AccessDenied', 'overlayPid mismatch');
                return;
            }
            if (overlayTitle && overlayTitle !== OVERLAY_DEFAULT_TITLE) {
                invocation.return_dbus_error('org.freedesktop.DBus.Error.AccessDenied', 'Invalid overlayTitle');
                return;
            }
            if (this._overlayPid > 0 && this._overlayPid !== callerPid) {
                const activeOverlay = this._trackedOverlay || this._findOverlayWindow();
                if (activeOverlay) {
                    invocation.return_dbus_error('org.freedesktop.DBus.Error.AccessDenied', 'Overlay owned by another process');
                    return;
                }
                this._disconnectTarget();
                this._disconnectOverlay();
            }
            this._overlayPid = callerPid;
            this._overlaySender = invocation.get_sender();
            this._overlayTitle = OVERLAY_DEFAULT_TITLE;
            this._targetPid = targetPid || 0;
            this._titleHint = titleHint || '';
            this._desiredVisible = true;
            this._syncOverlayNow();
            invocation.return_value(null);
        });
    }

    SyncOverlayAsync([overlayTitle, targetPid, titleHint, visible], invocation) {
        this._resolveCallerPid(invocation, callerPid => {
            if (!this._dbusImpl) {
                invocation.return_dbus_error('org.freedesktop.DBus.Error.Failed', 'Extension disabled');
                return;
            }
            if (callerPid <= 0 || this._overlayPid <= 0 || callerPid !== this._overlayPid) {
                invocation.return_dbus_error('org.freedesktop.DBus.Error.AccessDenied', 'Not overlay owner');
                return;
            }
            if (overlayTitle && overlayTitle !== OVERLAY_DEFAULT_TITLE) {
                invocation.return_dbus_error('org.freedesktop.DBus.Error.AccessDenied', 'Invalid overlayTitle');
                return;
            }
            this._overlayTitle = OVERLAY_DEFAULT_TITLE;
            if (targetPid !== undefined)
                this._targetPid = targetPid || 0;
            if (titleHint !== undefined)
                this._titleHint = titleHint || '';
            this._desiredVisible = Boolean(visible);
            this._syncOverlayNow();
            invocation.return_value(null);
        });
    }

    DetachOverlayAsync([overlayTitle], invocation) {
        this._resolveCallerPid(invocation, callerPid => {
            if (!this._dbusImpl) {
                invocation.return_dbus_error('org.freedesktop.DBus.Error.Failed', 'Extension disabled');
                return;
            }
            if (this._overlayPid === 0) {
                invocation.return_value(null);
                return;
            }
            if (callerPid <= 0 || callerPid !== this._overlayPid) {
                invocation.return_dbus_error('org.freedesktop.DBus.Error.AccessDenied', 'Not overlay owner');
                return;
            }
            if (overlayTitle && overlayTitle !== OVERLAY_DEFAULT_TITLE) {
                invocation.return_dbus_error('org.freedesktop.DBus.Error.AccessDenied', 'Invalid overlayTitle');
                return;
            }
            this._overlayPid = 0;
            this._overlaySender = null;
            this._targetPid = 0;
            this._titleHint = '';
            this._desiredVisible = false;
            this._disconnectTarget();
            this._disconnectOverlay();
            invocation.return_value(null);
        });
    }

    GetOverlayState() {
        const overlayWin = this._trackedOverlay || this._findOverlayWindow();
        const info = this._findTargetInfo(this._targetPid, this._titleHint);
        const actors = global.get_window_actors();
        let targetActorIdx = -1;
        let overlayActorIdx = -1;
        for (let i = 0; i < actors.length; i++) {
            const w = actors[i].get_meta_window?.();
            if (!w)
                continue;
            if (info && w === info.win)
                targetActorIdx = i;
            if (overlayWin && w === overlayWin)
                overlayActorIdx = i;
        }
        const oRect = overlayWin ? overlayWin.get_frame_rect() : null;
        const overlayActor = overlayWin?.get_compositor_private?.();
        return JSON.stringify({
            attached: Boolean(overlayWin),
            targetFound: Boolean(info),
            target: info ? {
                id: info.wid,
                pid: info.win.get_pid(),
                x: info.rect.x,
                y: info.rect.y,
                width: info.rect.width,
                height: info.rect.height,
                maximized: info.maximized,
                focused: info.win.has_focus(),
                coveredByOther: info.coveredByOther,
                fullyCovered: info.fullyCovered,
            } : null,
            overlay: overlayWin && oRect ? {
                x: oRect.x,
                y: oRect.y,
                width: oRect.width,
                height: oRect.height,
                above: Boolean(overlayWin.above),
                maximized: isMaximized(overlayWin),
                visible: Boolean(overlayActor?.visible),
            } : null,
            overlayAboveTarget: overlayActorIdx > targetActorIdx && targetActorIdx >= 0,
        });
    }
}
