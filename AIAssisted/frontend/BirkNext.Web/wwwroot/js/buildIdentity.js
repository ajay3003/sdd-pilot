// 2026-12-13: which build of BirkNext this tab runs, and whether the server now serves another one.
// The build identity is the boot manifest's own hash (_framework/blazor.boot.json → resources.hash): every build that changes any assembly or
// framework file writes a new one, in a Debug build served by the dev server as well as in a publish. The hash this tab booted with is captured
// while Blazor loads it (Blazor.start's loadBootResource, type "manifest"); Components/BuildUpdateNotice.razor compares it with the served one
// every minute and when the window gets focus, and offers a Reload. Nothing here reloads by itself.
(function () {
    const manifestUrl = "_framework/blazor.boot.json";
    let running = null;
    let watcher = null;
    let lastFocusCheck = 0;

    function hashOf(manifest) {
        return manifest && manifest.resources && typeof manifest.resources.hash === "string" ? manifest.resources.hash : null;
    }

    async function served() {
        try {
            const response = await fetch(manifestUrl, { cache: "no-store", credentials: "include" });
            if (!response.ok) return null;
            return hashOf(await response.json());
        } catch {
            return null;
        }
    }

    function onFocus() {
        if (document.visibilityState === "hidden" || !watcher) return;
        const now = Date.now();
        if (now - lastFocusCheck < 10000) return; // focus flips often: at most one check per 10 s
        lastFocusCheck = now;
        watcher.invokeMethodAsync("CheckNowAsync").catch(() => { });
    }

    let started = false;
    let diagnosing = null;

    async function sha256(buffer) {
        const digest = new Uint8Array(await crypto.subtle.digest("SHA-256", buffer));
        let binary = "";
        for (const b of digest) binary += String.fromCharCode(b);
        return "sha256-" + btoa(binary);
    }

    // 2026-12-13 (full workflow run): a start against files from two builds (the manifest of one, an assembly of another) shows Blazor's own error
    // bar, but Blazor.start does not reject in time (the runtime retries the resource first), so the bar kept «An unhandled error has occurred».
    // When the bar appears before the app has started, BirkNext's own assemblies are compared with the integrity the served manifest names: a
    // mismatch is a rebuild while loading. Only on that failure path; nothing is downloaded on a normal start.
    async function filesFromAnotherBuild() {
        try {
            const response = await fetch(manifestUrl, { cache: "no-store", credentials: "include" });
            if (!response.ok || !crypto || !crypto.subtle) return false;
            const assemblies = ((await response.json()).resources || {}).assembly || {};
            for (const [name, integrity] of Object.entries(assemblies)) {
                if (!name.startsWith("BirkNext.") || typeof integrity !== "string") continue;
                const file = await fetch("_framework/" + name, { cache: "no-cache", credentials: "include" });
                if (!file.ok || await sha256(await file.arrayBuffer()) !== integrity) return true;
            }
        } catch { /* cannot tell: the plain «could not start» message stays */ }
        return false;
    }

    /** True when the files being loaded come from another build than the one this tab started with (computed once). */
    function rebuiltWhileLoading() {
        diagnosing ??= (async () => {
            const now = await served();
            return (running !== null && now !== null && now !== running) || await filesFromAnotherBuild();
        })();
        return diagnosing;
    }

    // Blazor shows #blazor-error-ui itself when loading fails. Before the app has started, the bar says «rebuilt while loading» when that is
    // proven, whatever Blazor.start does; any other error keeps Blazor's own text (an error in the first render is the app's, not a start failure).
    function watchErrorBar() {
        const ui = document.getElementById("blazor-error-ui");
        if (!ui || typeof MutationObserver === "undefined") return;
        const observer = new MutationObserver(() => {
            if (started) { observer.disconnect(); return; }
            if (ui.style.display === "block" && !ui.hasAttribute("data-start-failure"))
                rebuiltWhileLoading().then(rebuilt => { if (rebuilt && !started) showStartFailure(true); });
        });
        observer.observe(ui, { attributes: true, attributeFilter: ["style"] });
    }
    if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", watchErrorBar, { once: true });
    else watchErrorBar();

    function showStartFailure(rebuilt) {
        const ui = document.getElementById("blazor-error-ui");
        if (!ui) return;
        const message = ui.querySelector("[data-error-message]");
        if (message) {
            message.textContent = rebuilt
                ? "BirkNext was rebuilt while loading — reload to start the new version."
                : "BirkNext could not start — reload the page. If it happens again, the server may still be updating.";
        }
        ui.setAttribute("data-start-failure", rebuilt ? "rebuilt" : "failed");
        ui.style.display = "block";
    }

    window.birknextBuild = {
        /** The hash this tab booted with (null until known). */
        running: () => running,
        /** { running, served }: the hash this tab runs and the one the server serves now (null when it cannot be read). */
        check: async function () {
            const now = await served();
            if (running === null) running = now; // boot capture unavailable: the first read stands in
            return { running: running, served: now };
        },
        watch: function (dotnetRef) {
            watcher = dotnetRef;
            window.addEventListener("focus", onFocus);
            document.addEventListener("visibilitychange", onFocus);
        },
        unwatch: function () {
            watcher = null;
            window.removeEventListener("focus", onFocus);
            document.removeEventListener("visibilitychange", onFocus);
        },
        /** Blazor.start option: loads the boot manifest as Blazor would and keeps its hash as this tab's build. */
        loadBootResource: function (type, name, defaultUri) {
            if (type !== "manifest") return undefined;
            return fetch(defaultUri, { method: "GET", credentials: "include", cache: "no-cache" }).then(response => {
                if (response.ok) response.clone().json().then(m => { running = hashOf(m); }).catch(() => { });
                return response;
            });
        },
        /** Blazor.start failed (an integrity or resource error while loading): say so plainly instead of a spinner that never ends. */
        startFailed: async function (error) {
            console.error("BirkNext could not start", error);
            const text = String(error && (error.message || error)).toLowerCase();
            const rebuilt = text.includes("integrity") || text.includes("digest") || text.includes("failed to fetch") || text.includes("failed to load")
                || await rebuiltWhileLoading();
            showStartFailure(rebuilt);
        },
        /** Blazor.start resolved: later errors are the app's own (Blazor's bar keeps its text). */
        started: function () { started = true; },
    };
})();
