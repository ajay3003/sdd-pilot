"""BirkNext UI kit: generates wwwroot/ui-tokens.css.

Colour system after Designsystemet (Digdir, https://www.designsystemet.no/no/fundamentals/theme/colors): every scale has 16 roles in five groups
(background, surface, border, text, base). Each role takes the lightest palette shade that meets the WCAG contrast Designsystemet states for it:
  border-default        3:1   against the backgrounds, surface-default and surface-tinted
  border-strong         3:1   against every background and surface
  text-subtle           4.5:1 against the backgrounds, surface-default and surface-tinted
  text-default          4.5:1 against every background and surface
  base-contrast-default 4.5:1 against base-default and base-hover
  base-contrast-subtle  4.5:1 against base-default
  base-default          3:1   against the backgrounds and surface-default (WCAG 1.4.11)
The «UI Template» tests (BirkNext.Web.Tests, Category=UiTemplate) read the generated file and check the same pairs, so a hand edit that breaks
contrast fails there. Run:  python -I tools/generate-tokens.py   (from frontend/BirkNext.Ui)
"""
import pathlib, sys

PALETTES = {  # 50 … 950, Tailwind-style palettes; accent is BirkNext's existing primary blue (#2563eb = 600)
    "accent":  ["#eff6ff", "#dbeafe", "#bfdbfe", "#93c5fd", "#60a5fa", "#3b82f6", "#2563eb", "#1d4ed8", "#1e40af", "#1e3a8a", "#172554"],
    "neutral": ["#f8fafc", "#f1f5f9", "#e2e8f0", "#cbd5e1", "#94a3b8", "#64748b", "#475569", "#334155", "#1e293b", "#0f172a", "#020617"],
    "success": ["#f0fdf4", "#dcfce7", "#bbf7d0", "#86efac", "#4ade80", "#22c55e", "#16a34a", "#15803d", "#166534", "#14532d", "#052e16"],
    "danger":  ["#fef2f2", "#fee2e2", "#fecaca", "#fca5a5", "#f87171", "#ef4444", "#dc2626", "#b91c1c", "#991b1b", "#7f1d1d", "#450a0a"],
    "warning": ["#fffbeb", "#fef3c7", "#fde68a", "#fcd34d", "#fbbf24", "#f59e0b", "#d97706", "#b45309", "#92400e", "#78350f", "#451a03"],
    "info":    ["#f0f9ff", "#e0f2fe", "#bae6fd", "#7dd3fc", "#38bdf8", "#0ea5e9", "#0284c7", "#0369a1", "#075985", "#0c4a6e", "#082f49"],
    "brand1":  ["#f5f3ff", "#ede9fe", "#ddd6fe", "#c4b5fd", "#a78bfa", "#8b5cf6", "#7c3aed", "#6d28d9", "#5b21b6", "#4c1d95", "#2e1065"],
}
STEPS = [50, 100, 200, 300, 400, 500, 600, 700, 800, 900, 950]


def rgb(h): return tuple(int(h[i:i + 2], 16) / 255 for i in (1, 3, 5))
def hexs(c): return "#" + "".join(f"{round(max(0, min(1, v)) * 255):02x}" for v in c)
def mix(a, b, t): return hexs(tuple(x + (y - x) * t for x, y in zip(rgb(a), rgb(b))))


def lum(h):
    def ch(v): return v / 12.92 if v <= 0.04045 else ((v + 0.055) / 1.055) ** 2.4
    r, g, b = (ch(v) for v in rgb(h))
    return 0.2126 * r + 0.7152 * g + 0.0722 * b


def contrast(a, b):
    la, lb = sorted((lum(a), lum(b)), reverse=True)
    return (la + 0.05) / (lb + 0.05)


def pick(candidates, against, ratio, what):
    for c in candidates:
        if all(contrast(c, x) >= ratio for x in against): return c
    sys.exit(f"no shade meets {ratio}:1 for {what}")


def scale(name, dark):
    p = dict(zip(STEPS, PALETTES[name]))
    n = dict(zip(STEPS, PALETTES["neutral"]))
    t = {}
    if not dark:
        t["background-default"] = "#ffffff"
        t["background-tinted"] = p[50]
        t["surface-default"] = "#ffffff"
        t["surface-tinted"] = p[50] if name != "neutral" else n[100]
        t["surface-hover"] = p[100] if name != "neutral" else n[200]
        t["surface-active"] = p[200] if name != "neutral" else n[300]
        t["border-subtle"] = p[200]
        lighter_first = [p[s] for s in (400, 500, 600, 700, 800, 900)]
        darker_first = lighter_first
    else:
        bg = "#0b1120"
        t["background-default"] = bg
        t["background-tinted"] = mix(bg, p[900], 0.35)
        t["surface-default"] = "#131b2e"
        t["surface-tinted"] = mix("#131b2e", p[800], 0.30)
        t["surface-hover"] = mix("#131b2e", p[700], 0.40)
        t["surface-active"] = mix("#131b2e", p[600], 0.45)
        t["border-subtle"] = mix("#131b2e", p[700], 0.55)
        lighter_first = [p[s] for s in (600, 500, 400, 300, 200, 100, 50)]
        darker_first = lighter_first
    backgrounds = [t["background-default"], t["background-tinted"]]
    main = backgrounds + [t["surface-default"], t["surface-tinted"]]
    every = main + [t["surface-hover"], t["surface-active"]]
    t["border-default"] = pick(darker_first, main, 3, f"{name} border-default")
    after = darker_first[darker_first.index(t["border-default"]) + 1:]
    t["border-strong"] = pick(after, every, 3, f"{name} border-strong")
    t["text-subtle"] = pick(darker_first, main, 4.5, f"{name} text-subtle")
    strong_text = [p[s] for s in ((800, 900, 950) if not dark else (100, 50))] + (["#ffffff"] if dark else [])
    t["text-default"] = pick(strong_text, every, 4.5, f"{name} text-default")
    # base: a solid fill (buttons). Light: white text on it; dark: the darkest background colour on it, whichever passes.
    on = "#ffffff" if not dark else "#0b1120"
    bases = [p[s] for s in ((600, 700, 800, 900) if not dark else (400, 300, 200))]
    base = pick(bases, [on], 4.5, f"{name} base-default (text on it)")
    if contrast(base, t["background-default"]) < 3: sys.exit(f"{name} base-default below 3:1 against the background")
    i = bases.index(base)
    t["base-default"] = base
    t["base-hover"] = bases[i + 1] if i + 1 < len(bases) else mix(base, on if dark else "#000000", 0.15)
    t["base-active"] = bases[i + 2] if i + 2 < len(bases) else mix(t["base-hover"], on if dark else "#000000", 0.15)
    if contrast(on, t["base-hover"]) < 4.5: t["base-hover"] = mix(base, "#000000" if not dark else "#ffffff", 0.12)
    t["base-contrast-default"] = on
    subtle = [p[s] for s in (100, 50)] if not dark else [p[s] for s in (950, 900)]
    t["base-contrast-subtle"] = pick(subtle + [on], [base], 4.5, f"{name} base-contrast-subtle")
    return t


ROLES = ["background-default", "background-tinted", "surface-default", "surface-tinted", "surface-hover", "surface-active", "border-subtle",
         "border-default", "border-strong", "text-subtle", "text-default", "base-default", "base-hover", "base-active", "base-contrast-subtle",
         "base-contrast-default"]


# 2026-12-13 (user rule: one status → colour mapping for every bar of test results, owned by the kit). The same values are in C#
# (BirkNext.Ui/TestStatus.cs, TestStatusStyle.Hex) for HTML written outside Razor; UiKitStatusColourTests keeps the two equal.
# Passed green, Failed red, Blocked orange, Not run light grey, No test case lighter neutral (drawn hatched with the stripe colour).
STATUS = {
    False: {"passed": "#15803d", "failed": "#dc2626", "blocked": "#ea580c", "not-run": "#94a3b8", "no-test-case": "#e2e8f0", "no-test-case-stripe": "#cbd5e1"},
    True: {"passed": "#4ade80", "failed": "#f87171", "blocked": "#fb923c", "not-run": "#64748b", "no-test-case": "#283548", "no-test-case-stripe": "#475569"},
}


def status_block(dark):
    track = scale("neutral", dark)["surface-tinted"]
    for s in ("passed", "failed", "blocked"):
        if contrast(STATUS[dark][s], track) < 3: sys.exit(f"status {s} below 3:1 against the bar's track ({'dark' if dark else 'light'})")
    return "\n".join(f"    --ui-status-{k}: {v};" for k, v in STATUS[dark].items())


def block(dark):
    lines = []
    for name in PALETTES:
        t = scale(name, dark)
        lines += [f"    --ui-color-{name}-{r}: {t[r]};" for r in ROLES]
    lines += ["    /* Test status colours (StatusBar; the one rule for bars of test results). */", status_block(dark)]
    return "\n".join(lines)


css = f"""/* BirkNext UI kit — colour tokens. GENERATED by tools/generate-tokens.py: do not edit by hand.
   Roles after Designsystemet (Digdir): <scale>-<background|surface|border|text|base>-<variant>, each meeting the WCAG contrast stated there.
   Light is the default; dark applies with data-theme="dark" on <html> (the app is light-only today, so dark never applies by itself). */
:root {{
{block(False)}
    /* Shape, space and type (Designsystemet sizes: sm/md/lg; md is the default). */
    --ui-radius-sm: 4px;
    --ui-radius-md: 8px;
    --ui-radius-lg: 12px;
    --ui-radius-full: 9999px;
    --ui-space-1: 0.25rem;
    --ui-space-2: 0.5rem;
    --ui-space-3: 0.75rem;
    --ui-space-4: 1rem;
    --ui-space-5: 1.5rem;
    --ui-space-6: 2rem;
    --ui-font-size-sm: 0.8125rem;
    --ui-font-size-md: 0.9375rem;
    --ui-font-size-lg: 1.125rem;
    --ui-shadow-sm: 0 1px 2px rgba(15, 23, 42, 0.06);
    --ui-shadow-md: 0 1px 3px rgba(15, 23, 42, 0.08), 0 4px 12px rgba(15, 23, 42, 0.06);
    --ui-focus-ring: 0 0 0 2px var(--ui-color-neutral-background-default), 0 0 0 4px var(--ui-color-accent-base-default);
    --ui-target-min: 24px; /* WCAG 2.5.8 target size (minimum) */
}}

:root[data-theme="dark"] {{
{block(True)}
}}
"""
out = pathlib.Path(__file__).resolve().parent.parent / "wwwroot" / "ui-tokens.css"
out.parent.mkdir(parents=True, exist_ok=True)
out.write_text(css, encoding="utf-8", newline="\n")
print(f"wrote {out}")
