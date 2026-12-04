// BirkNext Browser Companion — journey recording (2026-12-04).
//
// While BirkNext records a journey, what the tester does on an approved page is described as typed steps: a page reached
// (route, document title, main heading), a click, an option chosen, a field filled. An element is described with the
// element picker's own describe() — identity and ranked selectors, never HTML. A typed value is NEVER read: a filled
// field is recorded as "filled" only, and a password field is not recorded at all. Observation only: nothing here
// prevents, delays or changes what the page does with the event.
(function (root) {
  'use strict';

  const sanitize = root.BirkNextCompanion && root.BirkNextCompanion.sanitize
    ? root.BirkNextCompanion.sanitize : (typeof require === 'function' ? require('./sanitize.js') : null);

  /** What a click means: the nearest control a person operates, not the <span> under the pointer. */
  const CONTROL = 'a[href], button, summary, select, textarea, input:not([type=hidden]), [role=button], [role=link], [role=tab], '
    + '[role=menuitem], [role=checkbox], [role=radio], [role=switch], [role=option], [role=combobox], [role=textbox]';
  const TEXT_INPUTS = ['text', 'search', 'email', 'tel', 'url', 'number', 'date', 'datetime-local', 'month', 'week', 'time'];
  const SHORT = 80;

  function short(value) {
    if (value == null) return null;
    const collapsed = String(value).replace(/\s+/g, ' ').trim();
    return collapsed ? sanitize.text(collapsed, SHORT) : null;
  }

  function controlOf(el) {
    if (!el || el.nodeType !== 1 || typeof el.closest !== 'function') return null;
    if (el.closest('[data-birknext-picker]')) return null; // the picker's own overlay is never a step
    return el.closest(CONTROL);
  }

  function isTextField(el) {
    const tag = el.tagName.toLowerCase();
    if (tag === 'textarea') return true;
    if (tag !== 'input') return false;
    return TEXT_INPUTS.includes((el.getAttribute('type') || 'text').toLowerCase());
  }

  function isPassword(el) {
    return el.tagName.toLowerCase() === 'input' && (el.getAttribute('type') || '').toLowerCase() === 'password';
  }

  /** The step kind for an event on a control, or null when the event is not a step (a click into a text field, a password). */
  function kindOf(el, eventType) {
    if (!el || isPassword(el)) return null;
    const tag = el.tagName.toLowerCase();
    if (eventType === 'click') return tag === 'select' || isTextField(el) ? null : 'Click';
    if (eventType === 'change') {
      if (tag === 'select') return 'Select';
      if (isTextField(el)) return 'Fill';
    }
    return null;
  }

  /** The chosen option's visible text (a list label, not something typed). */
  function optionText(el) {
    if (el.tagName.toLowerCase() !== 'select') return null;
    const option = el.selectedOptions && el.selectedOptions[0];
    return option ? short(option.textContent) : null;
  }

  /** The page's main heading as a person reads it: the first h1 (or level-1 heading role), short. */
  function headingOf(doc) {
    const h = doc.querySelector('h1, [role=heading][aria-level="1"]');
    return h ? short(h.textContent) : null;
  }

  /**
   * One recorded step for a DOM event, or null when the event is not a step. `picker` is the element picker
   * (describe gives identity + selectors). Never throws: a step that cannot be described is simply not recorded.
   */
  function capture(doc, win, target, eventType, picker) {
    try {
      const el = controlOf(target);
      const kind = kindOf(el, eventType);
      if (!kind || !picker || typeof picker.describe !== 'function') return null;
      const described = picker.describe(doc, win, el);
      if (!described || described.error || !described.descriptor) return null;
      return { kind, element: described.descriptor, optionText: kind === 'Select' ? optionText(el) : null };
    } catch {
      return null;
    }
  }

  /** The step for a page that finished loading: route, title and main heading. */
  function page(doc, route) {
    try {
      return { kind: 'Page', route: String(route || '/'), title: short(doc.title), heading: headingOf(doc) };
    } catch {
      return null;
    }
  }

  const api = { capture, page, controlOf, kindOf, headingOf, CONTROL };
  root.BirkNextCompanion = Object.assign(root.BirkNextCompanion || {}, { recorder: api });
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
})(typeof globalThis !== 'undefined' ? globalThis : this);
