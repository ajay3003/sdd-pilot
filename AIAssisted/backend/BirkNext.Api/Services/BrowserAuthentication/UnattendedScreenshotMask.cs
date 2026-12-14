using BirkNext.BrowserAuthentication;
using Microsoft.Playwright;

namespace BirkNext.Api.Services.BrowserAuthentication;

/// <summary>
/// 2026-12-14 (privacy: a proof-up or account-picker screenshot could show the AVD Windows user's full e-mail address): every screenshot BirkNext
/// takes during an unattended login — step screens, failure screens, the visible-window comparison run — goes through here. Before the screenshot
/// every frame of the page is masked with the same rule as <see cref="BrowserAuthenticationText.MaskAccounts"/> (visible text, input values and
/// placeholders, title/aria-label/alt): the test identity stays, any other address becomes «a different account (@domain)». The pattern, the
/// wording and the trimmed test identity are passed in from C#, so the two cannot drift apart.
/// <para>Fail closed: a frame that cannot be masked (script error, unreachable, a frame that appeared meanwhile) or an address still on the page
/// after the screenshot means the screenshot is not saved. Right after the screenshot the original text is put back (only where the page has not
/// changed it since), so what the flow reads next — which account Entra asked about — is the real text.</para>
/// </summary>
internal static class UnattendedScreenshotMask
{
    /// <summary>Tests only: runs after the page is masked and before the screenshot (reads the DOM as it is screenshotted).</summary>
    internal static readonly AsyncLocal<Func<IPage, Task>?> AtScreenshot = new();

    private static readonly TimeSpan FrameTimeout = TimeSpan.FromSeconds(3);

    /// <summary>The masking rule in JavaScript: <c>(text, pattern, identity, format) =&gt; masked</c>; identity already trimmed (may be empty).
    /// Mirrors <see cref="BrowserAuthenticationText.MaskAccounts"/>, <see cref="BrowserAuthenticationText.SameAddress"/> and
    /// <see cref="BrowserAuthenticationText.OtherAccountText"/>.</summary>
    internal const string MaskTextFunction = """
        (text, pattern, identity, format) => {
          const upper = s => s.replace(/[a-z]/g, c => c.toUpperCase());
          const id = identity ? upper(identity) : '';
          return String(text ?? '').replace(new RegExp(pattern, 'g'), m =>
            id && m.length === identity.length && upper(m) === id ? m : format.split('{domain}').join(m.slice(m.lastIndexOf('@') + 1)));
        }
        """;

    /// <summary>Masks (mode «mask») or counts what is still unmasked (mode «check») in one frame's document, open shadow roots included.
    /// Password and hidden inputs are not shown and are never touched. «mask» keeps what it changed on the window for <see cref="RestoreScript"/>;
    /// a failure part-way puts back what it changed and throws.</summary>
    private const string FrameScript = "([mode, pattern, identity, format]) => {\n  const maskText = " + MaskTextFunction + """
        ;
          const KEY = '__birkNextMasked';
          const attrs = ['title', 'aria-label', 'alt', 'placeholder', 'value'];
          const hiddenInput = el => el.tagName === 'INPUT' && /^(hidden|password)$/i.test(el.type || '');
          const visit = fn => {
            const roots = [document];
            for (let r = 0; r < roots.length; r++) {
              const walker = document.createTreeWalker(roots[r], NodeFilter.SHOW_ELEMENT | NodeFilter.SHOW_TEXT);
              for (let n = walker.nextNode(); n; n = walker.nextNode()) {
                if (n.nodeType === 3) {
                  const p = n.parentNode ? n.parentNode.nodeName : '';
                  if (p !== 'SCRIPT' && p !== 'STYLE') fn(n, 'text', null);
                  continue;
                }
                if (n.shadowRoot) roots.push(n.shadowRoot);
                if (hiddenInput(n)) continue;
                for (const a of attrs) if (n.hasAttribute(a)) fn(n, 'attr', a);
                if (n.tagName === 'INPUT' || n.tagName === 'TEXTAREA') fn(n, 'prop', 'value');
              }
            }
          };
          const read = (n, kind, name) => kind === 'text' ? n.nodeValue : kind === 'attr' ? n.getAttribute(name) : n.value;
          const write = (n, kind, name, v) => { if (kind === 'text') n.nodeValue = v; else if (kind === 'attr') n.setAttribute(name, v); else n.value = v; };
          const unmasked = () => { let left = 0; visit((n, kind, name) => { const v = read(n, kind, name); if (v != null && maskText(v, pattern, identity, format) !== v) left++; }); return left; };
          if (mode === 'check') return unmasked();
          const saved = [];
          try {
            visit((n, kind, name) => {
              const v = read(n, kind, name);
              if (v == null) return;
              const m = maskText(v, pattern, identity, format);
              if (m === v) return;
              write(n, kind, name, m);
              saved.push({ n, kind, name, v, m });
            });
            const left = unmasked();
            if (left > 0) throw new Error(left + ' value(s) could not be masked');
          } catch (e) {
            for (let i = saved.length - 1; i >= 0; i--) { const s = saved[i]; try { if (read(s.n, s.kind, s.name) === s.m) write(s.n, s.kind, s.name, s.v); } catch { } }
            throw e;
          }
          window[KEY] = (window[KEY] || []).concat(saved);
          return saved.length;
        }
        """;

    /// <summary>Puts back what <see cref="FrameScript"/> masked, newest first, only where the value is still the masked one (the page may have
    /// changed it since: its own change wins).</summary>
    private const string RestoreScript = """
        () => {
          const KEY = '__birkNextMasked';
          const saved = window[KEY] || [];
          delete window[KEY];
          const read = (n, kind, name) => kind === 'text' ? n.nodeValue : kind === 'attr' ? n.getAttribute(name) : n.value;
          let restored = 0;
          for (let i = saved.length - 1; i >= 0; i--) {
            const s = saved[i];
            try {
              if (read(s.n, s.kind, s.name) !== s.m) continue;
              if (s.kind === 'text') s.n.nodeValue = s.v; else if (s.kind === 'attr') s.n.setAttribute(s.name, s.v); else s.n.value = s.v;
              restored++;
            } catch { }
          }
          return restored;
        }
        """;

    /// <summary>
    /// Masks every frame of <paramref name="page"/>, takes a full-page screenshot, checks nothing unmasked appeared meanwhile, saves it to
    /// <paramref name="path"/> and restores the page. False: not saved, because other accounts could not be hidden (the caller notes
    /// <see cref="BrowserAuthenticationText.ScreenshotWithheldNote"/>). Playwright and file errors of the screenshot itself are thrown as before.
    /// </summary>
    public static async Task<bool> ScreenshotAsync(IPage page, string path, string? testIdentity)
    {
        var identity = testIdentity?.Trim() ?? "";
        var masked = new List<IFrame>();
        // A frame still loading would be masked empty and filled in meanwhile (then the screenshot is withheld): wait briefly for the page to load.
        try { await page.WaitForLoadStateAsync(LoadState.Load, new PageWaitForLoadStateOptions { Timeout = 2_000 }); }
        catch (Exception ex) when (ex is PlaywrightException or TimeoutException) { }
        try
        {
            if (!await MaskAllAsync(page, identity, masked)) return false;
            if (AtScreenshot.Value is { } probe) await probe(page);
            var png = await page.ScreenshotAsync(new PageScreenshotOptions { FullPage = true, Timeout = 5_000 });
            // A frame that appeared, or text that changed, while the screenshot was taken may show an address: then it is not saved.
            if (!await StillMaskedAsync(page, identity, masked)) return false;
            await File.WriteAllBytesAsync(path, png);
            return true;
        }
        finally { await RestoreAsync(masked); }
    }

    private static async Task<bool> MaskAllAsync(IPage page, string identity, List<IFrame> masked)
    {
        foreach (var frame in page.Frames)
        {
            if (frame.IsDetached) continue;
            try
            {
                await frame.EvaluateAsync<int>(FrameScript, Args("mask", identity)).WaitAsync(FrameTimeout);
                masked.Add(frame);
            }
            catch (Exception ex) when (ex is PlaywrightException or TimeoutException) { return false; }
        }
        return true;
    }

    private static async Task<bool> StillMaskedAsync(IPage page, string identity, List<IFrame> masked)
    {
        foreach (var frame in page.Frames)
        {
            if (frame.IsDetached) continue;
            if (!masked.Contains(frame)) return false;
            try
            {
                if (await frame.EvaluateAsync<int>(FrameScript, Args("check", identity)).WaitAsync(FrameTimeout) > 0) return false;
            }
            catch (Exception ex) when (ex is PlaywrightException or TimeoutException) { return false; }
        }
        return true;
    }

    private static async Task RestoreAsync(List<IFrame> masked)
    {
        foreach (var frame in masked)
        {
            if (frame.IsDetached) continue;
            try { await frame.EvaluateAsync<int>(RestoreScript).WaitAsync(FrameTimeout); }
            catch (Exception ex) when (ex is PlaywrightException or TimeoutException) { }
        }
    }

    private static object[] Args(string mode, string identity) =>
        [mode, BrowserAuthenticationText.EmailPatternText, identity, BrowserAuthenticationText.OtherAccountFormat];
}
