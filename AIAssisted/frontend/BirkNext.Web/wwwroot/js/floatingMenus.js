// 2026-12-08 (user: «why scrollbar in left column.. Its hiding menu ??»): the ⋯ menus of Planlegg og klargjør (.mtp-menu: test case, scenario,
// Testgruppe) open inside the left column, which scrolls on its own (overflow: auto). An absolutely placed menu was cut off there, and made the
// column grow a scrollbar. An open menu is now placed against the window (position: fixed) under its ⋯ button, right-aligned, and above it when
// there is no room below; it follows the button while the page or the column scrolls, and the column no longer clips it or scrolls for it.
(function () {
    const GAP = 4;

    function place(menu) {
        const anchor = menu.parentElement && menu.parentElement.querySelector(":scope > button");
        if (!anchor || !menu.isConnected) return;
        const b = anchor.getBoundingClientRect();
        menu.style.position = "fixed";
        menu.style.right = "auto";
        menu.style.maxHeight = "";
        const w = menu.offsetWidth, h = menu.offsetHeight;
        const vw = document.documentElement.clientWidth, vh = document.documentElement.clientHeight;
        const left = Math.max(GAP, Math.min(b.right - w, vw - w - GAP));
        const below = vh - b.bottom - GAP, above = b.top - GAP;
        let top;
        if (h <= below || below >= above) {
            top = b.bottom + GAP;
            if (h > below) menu.style.maxHeight = Math.max(120, below) + "px";
        } else {
            top = Math.max(GAP, b.top - GAP - h);
            if (h > above) menu.style.maxHeight = Math.max(120, above) + "px";
        }
        menu.style.left = left + "px";
        menu.style.top = top + "px";
    }

    function placeAll() { document.querySelectorAll(".mtp-menu").forEach(place); }

    let pending = false;
    function schedule() {
        if (pending) return;
        pending = true;
        requestAnimationFrame(function () { pending = false; placeAll(); });
    }

    function start() {
        new MutationObserver(function (records) {
            for (const r of records)
                for (const n of r.addedNodes)
                    if (n.nodeType === 1 && (n.classList.contains("mtp-menu") || n.querySelector(".mtp-menu"))) { placeAll(); return; }
        }).observe(document.body, { childList: true, subtree: true });
        window.addEventListener("scroll", schedule, true);
        window.addEventListener("resize", schedule);
        placeAll();
    }

    if (document.body) start(); else document.addEventListener("DOMContentLoaded", start);
    window.birknextFloatingMenus = { placeAll: placeAll };
})();
