/**
 * Server-driven actions and refreshable regions:
 * - [data-wl-action="/url"] (click): POSTs data-wl-payload (JSON) and applies the response —
 *   an HTML fragment into data-wl-target (or the closest [data-wl-widget]), or commands.
 *   Optional data-wl-method, data-wl-confirm (asked in the UI kit's dialog), data-wl-swap (inner|outer).
 * - [data-wl-refresh="/url"]: reloads its content from the URL; with
 *   data-wl-refresh-interval="seconds" (min 5) while the page is visible.
 */
import { askFirst } from './confirm.js';
import { textOf } from './core.js';
import { setBusy } from './dom.js';
import { isLocalUrl, isSameOrigin } from './url.js';

const MIN_INTERVAL_SECONDS = 5;

/** A request cancelled on purpose (a newer one replaced it, or the caller aborted): nothing to report. */
const isAbort = (error) => Boolean(error && error.name === 'AbortError');

/**
 * @param {{ http: any, commands: any, ui: any, bus: any, swap: Function, enhance: (root: Element) => void, unmount: (root: Element) => void, config?: any }} services
 */
export function createWidgets({ http, commands, ui, bus, swap, enhance, unmount, config }) {
  const timers = new Map();
  // Request keys are per element: two widgets with the same URL never cancel each other.
  const ids = new WeakMap();
  const asking = new WeakSet();
  let nextId = 0;
  const keyOf = (prefix, element, url) => {
    if (!ids.has(element)) ids.set(element, ++nextId);
    return `${prefix}:${ids.get(element)}:${url}`;
  };
  let listening = false;

  /** Starts click handling and refresh timers in root. */
  function bind(root) {
    if (!listening) {
      listening = true;
      document.addEventListener('click', onClick);
    }
    const elements = root.matches && root.matches('[data-wl-refresh-interval]') ? [root] : [];
    elements.push(...root.querySelectorAll('[data-wl-refresh-interval]'));
    for (const element of elements) schedule(element);
  }

  function onClick(event) {
    const element = event.target instanceof Element ? event.target.closest('[data-wl-action]') : null;
    if (!element || event.defaultPrevented) return;
    event.preventDefault();
    action(element);
  }

  /**
   * Runs the action of element.
   * @param {HTMLElement} element
   */
  async function action(element) {
    const url = element.getAttribute('data-wl-action');
    if (!isLocalUrl(url)) {
      console.warn('WebLogic: data-wl-action must be a local URL', url);
      return null;
    }
    // Taken now: a refresh may replace the element while the question is open, and what was clicked still counts.
    const method = (element.getAttribute('data-wl-method') || 'POST').toUpperCase();
    const mode = element.getAttribute('data-wl-swap') || 'inner';
    const into = target(element);

    let payload = {};
    const raw = element.getAttribute('data-wl-payload');
    if (raw) {
      try {
        payload = JSON.parse(raw);
      } catch {
        console.warn('WebLogic: data-wl-payload is not valid JSON');
        return null;
      }
    }

    // While the dialog is open the element cannot be clicked again, but action() can be called.
    if (element.hasAttribute('data-wl-confirm')) {
      if (asking.has(element)) return null;
      asking.add(element);
      const go = await askFirst(element, ui).finally(() => asking.delete(element));
      if (!go) return null;
    }

    setBusy(element, true);
    try {
      const result = await http.request(url, {
        method,
        json: method === 'GET' ? undefined : payload,
        key: keyOf('action', element, url),
        headers: { Accept: 'application/json, text/html' }
      });
      apply(element, result, into && !into.isConnected ? target(element, true) : into, mode);
      bus.emit('action:done', { element, url, data: result.data });
      return result.data;
    } catch (error) {
      if (isAbort(error)) return null;
      ui.toast(error && error.problem ? error.problem.detail || error.problem.title : textOf(config, 'actionFailed'), 'danger');
      bus.emit('action:error', { element, url, error });
      return null;
    } finally {
      setBusy(element, false);
    }
  }

  /**
   * Reloads a [data-wl-refresh] element.
   * @param {HTMLElement} element
   * @param {boolean} [timed] The interval asked, not a person or the app.
   */
  async function refresh(element, timed = false) {
    const url = element.getAttribute('data-wl-refresh');
    if (!isLocalUrl(url)) return false;
    try {
      const result = await http.request(url, { key: keyOf('refresh', element, url), headers: { Accept: 'text/html' }, background: timed === true });
      apply(element, result, element, element.getAttribute('data-wl-swap') || 'inner');
      return true;
    } catch (error) {
      if (isAbort(error)) return false;
      bus.emit('refresh:error', { element, url, error });
      return false;
    }
  }

  function apply(element, result, into, mode) {
    // A redirect to another origin answers with that site's content: never swap it in or run its commands.
    const sameOrigin = isSameOrigin(result.response.url || globalThis.location.href, globalThis.location.origin);
    const fragment = result.headers.get('X-WebLogic-Fragment') === '1' && typeof result.data === 'string' && sameOrigin;
    if (fragment && into) {
      if (mode === 'outer') unmount(into);
      else for (const child of [...into.children]) unmount(child);
      for (const inserted of swap(into, result.data, mode === 'outer' ? 'outer' : 'inner')) enhance(inserted);
      return;
    }
    const data = sameOrigin && result.data && typeof result.data === 'object' ? result.data : {};
    if (typeof data.message === 'string' && data.message) ui.toast(data.message, 'success');
    if (Array.isArray(data.commands)) commands.run(data.commands);
  }

  /** @param {boolean} [again] The first target left the page: only a selector can find its successor. */
  function target(element, again = false) {
    const selector = element.getAttribute('data-wl-target');
    if (selector) {
      try {
        return document.querySelector(selector);
      } catch {
        return null;
      }
    }
    return again ? null : element.closest('[data-wl-widget]') || element;
  }

  function schedule(element) {
    if (timers.has(element)) return;
    const seconds = Math.max(MIN_INTERVAL_SECONDS, Number(element.getAttribute('data-wl-refresh-interval')) || 0);
    const id = setInterval(() => {
      if (!element.isConnected) {
        clearInterval(id);
        timers.delete(element);
        return;
      }
      if (document.visibilityState === 'visible') refresh(element, true);
    }, seconds * 1000);
    timers.set(element, id);
  }

  return { bind, action, refresh };
}
