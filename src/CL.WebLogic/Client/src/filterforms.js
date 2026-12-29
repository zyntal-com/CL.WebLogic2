/**
 * Filters the server applies: <form method="get" data-wl-filter> navigates (partially, where the page allows it) when
 * it is submitted or one of its selects changes. Empty fields stay out of the address, the page does not scroll, and
 * the control that had the focus has it again.
 */
import { queryUrl } from './forms.js';

const SELECTOR = 'form[data-wl-filter]';
const TYPED = new Set(['text', 'search', 'email', 'tel', 'url', 'number', 'textarea']);

/**
 * The address of a filter form: queryUrl without the fields that are empty.
 * @param {string} action
 * @param {Iterable<[string, any]>} data
 * @param {string} baseUrl
 * @param {string} [csrfField]
 */
export function filterUrl(action, data, baseUrl, csrfField) {
  const filled = [...data].filter(([, value]) => (typeof value === 'string' ? value : value.name) !== '');
  return queryUrl(action, filled, baseUrl, csrfField);
}

/** How to find the focused control again on the next page; undefined when the focus is elsewhere. */
function keepFocus(form) {
  const active = document.activeElement;
  if (!active || active.form !== form) return undefined;
  const all = () => [...document.querySelectorAll(SELECTOR)];
  const formIndex = all().indexOf(form);
  const index = [...form.elements].indexOf(active);
  const { id, name, type, value } = active;
  return () => {
    if (active.isConnected) return active; // the form is outside the shell
    const next = (form.id && document.getElementById(form.id)) || all()[formIndex];
    if (!next) return null;
    const controls = [...next.elements];
    const choice = type === 'radio' || type === 'checkbox';
    const same = (id && controls.find((control) => control.id === id))
      || (name && controls.find((control) => control.name === name && (!choice || control.value === value)))
      || controls[index];
    if (same && TYPED.has(same.type)) {
      if (active.value !== value) same.value = active.value; // typed while the page was on its way
      if (typeof active.selectionStart === 'number') same.setSelectionRange?.(active.selectionStart, active.selectionEnd);
    }
    return same || null;
  };
}

/** @param {{ navigate: (url: string, options?: object) => any, config: any }} services */
export function createFilterForms({ navigate, config }) {
  let started = false;

  /** Navigates for the form; false when the browser should submit it itself. */
  function go(form, submitter) {
    const own = (name) => submitter?.getAttribute('form' + name) || form.getAttribute(name);
    const target = own('target');
    if ((own('method') || 'get').toLowerCase() !== 'get' || (target && target !== '_self') || form.closest('[data-wl-nav="off"]')) return false;
    const url = filterUrl(own('action') || globalThis.location.href, new FormData(form, submitter || undefined), document.baseURI, config.csrfField);
    if (new URL(url).origin !== globalThis.location.origin) return false;
    navigate(url, { scroll: false, focus: keepFocus(form) });
    return true;
  }

  function onSubmit(event) {
    const form = event.target;
    if (event.defaultPrevented || !form.matches?.(SELECTOR)) return;
    if (go(form, event.submitter)) event.preventDefault();
  }

  function onChange(event) {
    const select = event.target;
    if (event.defaultPrevented || select.localName !== 'select' || !select.form?.matches(SELECTOR)) return;
    go(select.form, null);
  }

  return {
    /** Listens on the window, so every handler on the page comes first: their preventDefault() wins. */
    start() {
      if (started) return;
      started = true;
      globalThis.addEventListener('submit', onSubmit);
      globalThis.addEventListener('change', onChange);
    }
  };
}
