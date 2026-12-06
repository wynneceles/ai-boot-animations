// KDE KWin 5/6 dynamic window tracking script for Antigravity Boot Animation.
// Copyright (C) 2026 wynneceles
// Licensed under the GNU General Public License v3.

(function () {
    const OVERLAY_TITLE = "AntigravityBootAnimationOverlay";
    const BUS_NAME = "io.github.wynneceles.AntigravityBootAnimation.KWinBridge";
    const OBJ_PATH = "/io/github/wynneceles/AntigravityBootAnimation/KWinBridge";
    const IFACE = BUS_NAME;

    let syncing = false;
    let lastPayloadJson = "";

    function toArray(seq) {
        if (!seq)
            return [];
        if (Array.isArray(seq))
            return seq;
        const out = [];
        if (typeof seq.length === "number") {
            for (let i = 0; i < seq.length; i++)
                out.push(seq[i]);
        }
        return out;
    }

    function getWindows() {
        if (typeof workspace.windowList === "function")
            return toArray(workspace.windowList());
        if (typeof workspace.clientList === "function")
            return toArray(workspace.clientList());
        return [];
    }

    function getStackingOrder() {
        if (typeof workspace.stackingOrder === "function")
            return toArray(workspace.stackingOrder());
        if (workspace.stackingOrder && typeof workspace.stackingOrder.length === "number")
            return toArray(workspace.stackingOrder);
        return getWindows();
    }

    function connectSignal(obj, name, fn) {
        if (obj && obj[name] && typeof obj[name].connect === "function")
            obj[name].connect(fn);
    }

    function isOnCurrentDesktop(w) {
        if (!w)
            return false;
        if (w.onAllDesktops)
            return true;
        const cur = workspace.currentDesktop;
        if (cur === undefined || cur === null)
            return true;
        if (Array.isArray(w.desktops)) {
            if (w.desktops.length === 0)
                return true;
            for (let i = 0; i < w.desktops.length; i++) {
                if (w.desktops[i] === cur)
                    return true;
            }
            return false;
        }
        if (typeof w.desktop === "number")
            return w.desktop === -1 || w.desktop === cur;
        return true;
    }

    function isOnCurrentActivity(w) {
        if (!w)
            return false;
        const cur = workspace.currentActivity;
        if (!cur || !Array.isArray(w.activities) || w.activities.length === 0)
            return true;
        for (let i = 0; i < w.activities.length; i++) {
            if (w.activities[i] === cur)
                return true;
        }
        return false;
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

    function isTargetMaximized(w, g) {
        if (w.fullScreen)
            return true;
        if (typeof w.maximizeMode === "number" && w.maximizeMode === 3)
            return true;
        if (typeof workspace.clientArea === "function" && typeof KWin !== "undefined" && KWin.MaximizeArea !== undefined) {
            try {
                const area = workspace.clientArea(KWin.MaximizeArea, w);
                if (area && Math.abs(g.width - area.width) <= 2 && Math.abs(g.height - area.height) <= 2)
                    return true;
            } catch (_e) {
            }
        }
        return false;
    }

    function bindWindow(w) {
        if (!w || w._agbaBound)
            return;
        w._agbaBound = true;
        const events = [
            "frameGeometryChanged",
            "geometryChanged",
            "interactiveMoveResizeStepped",
            "interactiveMoveResizeFinished",
            "clientStepUserMovedResized",
            "clientFinishUserMovedResized",
            "minimizedChanged",
            "desktopsChanged",
            "desktopChanged",
            "onAllDesktopsChanged",
            "activitiesChanged",
            "maximizedChanged",
            "clientMaximizedStateChanged",
            "fullScreenChanged",
            "closed",
            "windowClosed"
        ];
        for (let i = 0; i < events.length; i++)
            connectSignal(w, events[i], sync);
    }

    function sync() {
        if (syncing)
            return;
        syncing = true;
        try {
            const stack = getStackingOrder();
            const allWins = getWindows();
            for (let i = 0; i < allWins.length; i++)
                bindWindow(allWins[i]);
            for (let i = 0; i < stack.length; i++)
                bindWindow(stack[i]);

            let target = null;
            let targetIdx = -1;
            let overlay = null;
            let bestArea = 0;

            for (let i = 0; i < stack.length; i++) {
                const w = stack[i];
                if (!w || w.deleted)
                    continue;
                const caption = (w.caption || "").toString();
                if (caption === OVERLAY_TITLE) {
                    overlay = w;
                    continue;
                }
                if (w.minimized)
                    continue;
                if (!isOnCurrentDesktop(w) || !isOnCurrentActivity(w))
                    continue;
                const rc = (w.resourceClass || "").toString().toLowerCase();
                if (rc.indexOf("boot-animation") !== -1 ||
                    rc.indexOf("antigravitybootanimation") !== -1 ||
                    rc.indexOf("wynneceles") !== -1)
                    continue;
                if (rc.indexOf("antigravity") === -1)
                    continue;
                const g = w.frameGeometry;
                if (!g || g.width < 300 || g.height < 200)
                    continue;
                const area = g.width * g.height;
                if (area > bestArea) {
                    bestArea = area;
                    target = w;
                    targetIdx = i;
                }
            }

            let coveredByOther = false;
            let fullyCovered = false;
            let wantAbove = false;
            if (target) {
                const tg = target.frameGeometry;
                const targetPid = Number(target.pid || 0);
                for (let i = targetIdx + 1; i < stack.length; i++) {
                    const w = stack[i];
                    if (!w || w === target || w === overlay || w.deleted || w.minimized)
                        continue;
                    if (w.skipTaskbar || w.popupWindow || w.tooltip || w.notification || w.dock || w.desktopWindow)
                        continue;
                    if (!isOnCurrentDesktop(w) || !isOnCurrentActivity(w))
                        continue;
                    if (targetPid > 0 && Number(w.pid || 0) === targetPid)
                        continue;
                    const og = w.frameGeometry;
                    if (!og || og.width <= 0 || og.height <= 0)
                        continue;
                    if (rectsIntersect(tg, og)) {
                        coveredByOther = true;
                        if (rectContains(og, tg))
                            fullyCovered = true;
                    }
                }
                const activeWin = workspace.activeWindow !== undefined ? workspace.activeWindow : workspace.activeClient;
                const targetFocused = Boolean(activeWin && activeWin === target);
                wantAbove = targetFocused || !coveredByOther;
            }

            if (overlay) {
                overlay.skipTaskbar = true;
                overlay.skipPager = true;
                overlay.skipSwitcher = true;
                if (!target || (!wantAbove && fullyCovered)) {
                    overlay.keepAbove = false;
                    if (!overlay.minimized)
                        overlay.minimized = true;
                } else {
                    if (overlay.minimized)
                        overlay.minimized = false;
                    if (target.onAllDesktops) {
                        overlay.onAllDesktops = true;
                    } else if (Array.isArray(target.desktops) && Array.isArray(overlay.desktops)) {
                        overlay.onAllDesktops = false;
                        overlay.desktops = target.desktops.slice();
                    } else if (typeof target.desktop === "number" && typeof overlay.desktop === "number") {
                        overlay.desktop = target.desktop;
                    }

                    const tg = target.frameGeometry;
                    const nx = Math.round(tg.x);
                    const ny = Math.round(tg.y);
                    const nw = Math.round(tg.width);
                    const nh = Math.round(tg.height);
                    const og = overlay.frameGeometry;
                    if (!og || Math.round(og.x) !== nx || Math.round(og.y) !== ny ||
                        Math.round(og.width) !== nw || Math.round(og.height) !== nh) {
                        overlay.frameGeometry = Object.assign({}, tg, { x: nx, y: ny, width: nw, height: nh });
                    }
                    overlay.keepAbove = wantAbove;
                }
            }

            const payload = target ? {
                found: true,
                id: String(target.internalId || ""),
                pid: Number(target.pid || 0),
                x: Math.round(target.frameGeometry.x),
                y: Math.round(target.frameGeometry.y),
                width: Math.round(target.frameGeometry.width),
                height: Math.round(target.frameGeometry.height),
                maximized: isTargetMaximized(target, target.frameGeometry),
                visible: true,
                coveredByOther: coveredByOther,
                fullyCovered: fullyCovered
            } : { found: false };

            const payloadJson = JSON.stringify(payload);
            if (payloadJson !== lastPayloadJson) {
                lastPayloadJson = payloadJson;
                try {
                    callDBus(BUS_NAME, OBJ_PATH, IFACE, "ReportTarget", payloadJson);
                } catch (_e) {
                }
            }
        } finally {
            syncing = false;
        }
    }

    function onWindowAdded(w) {
        bindWindow(w);
        sync();
    }

    connectSignal(workspace, "windowAdded", onWindowAdded);
    connectSignal(workspace, "clientAdded", onWindowAdded);
    connectSignal(workspace, "windowRemoved", sync);
    connectSignal(workspace, "clientRemoved", sync);
    connectSignal(workspace, "windowActivated", sync);
    connectSignal(workspace, "clientActivated", sync);
    connectSignal(workspace, "currentDesktopChanged", sync);
    connectSignal(workspace, "currentActivityChanged", sync);
    connectSignal(workspace, "stackingOrderChanged", sync);
    sync();
})();
