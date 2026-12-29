/**
 * Controls that save at once: [data-wl-save="/url"] on a checkbox or switch, slider, select, text input or button sends
 * its value when it changes, shows how it went and goes back when it could not be saved (text someone typed is kept, and
 * marked as not saved).
 *
 * - data-wl-save-name: the JSON property (default: the control's name, then "value"); data-wl-payload: more JSON;
 *   data-wl-method (default POST); data-wl-confirm: ask first.
 * - Controls that send the same thing (URL, method, name and payload) save one setting and share one order. Each click
 *   on a plain button is an action of its own and is sent; of other controls only the newest waiting value is.
 * - A button with aria-pressed, or role="switch" and aria-checked, is a toggle; any other button sends its value.
 * - [data-wl-save-state] on the control is saving, saved or failed; [data-wl-save-status] in the same field shows it as
 *   text (data-wl-save-saving, -saved, -failed on the control change the words).
 * - Events on the control: wl:save (cancelable), wl:save-success, wl:save-error.
 */
import { askFirst } from './confirm.js';
import { textOf } from './core.js';
import { syncRange } from './range.js';
import { createSaveQueue } from './savequeue.js';
import { classNames, component, pageKit } from './kit.js';
import { isLocalUrl, isSameOrigin } from './url.js';

const SELECTOR = '[data-wl-save]';
const RANGE_DELAY = 250;
const SAVED_SHOWN = 2000;
const TEXTS = { saving: 'Saving…', saved: 'Saved' };

/** The aria attribute that holds a toggle button's state, or null. */
function toggleAttribute(element) {
  if (element.localName !== 'button') return null;
  if (element.hasAttribute('aria-pressed')) return 'aria-pressed';
  return element.getAttribute('role') === 'switch' && element.hasAttribute('aria-checked') ? 'aria-checked' : null;
}

const isText = (element) => element.localName === 'textarea' || (element.localName === 'input' && !['checkbox', 'range', 'color', 'date', 'time', 'datetime-local', 'month', 'week'].includes(element.type));
const isPlainButton = (element) => element.localName === 'button' && !toggleAttribute(element);

/** Why an element cannot save at once, or null. */
function unsupported(element) {
  if (element.localName === 'button' || element.localName === 'textarea') return null;
  if (element.localName === 'select') return element.multiple ? 'a multiple select' : null;
  if (element.localName !== 'input') return `<${element.localName}>`;
  return ['radio', 'file', 'password', 'hidden', 'submit', 'reset', 'image'].includes(element.type) ? `type="${element.type}"` : null;
}

const numeric = (element) => element.type === 'number' || element.type === 'range';
const convert = (element, text) => (numeric(element) ? (text === '' ? null : Number(text)) : text);

/** The value as it is sent: true/false, a number (null when empty) or text. */
export function readValue(element) {
  const toggle = toggleAttribute(element);
  if (toggle) return element.getAttribute(toggle) === 'true';
  return element.type === 'checkbox' ? element.checked : convert(element, element.value);
}

/** The value the server rendered. */
function renderedValue(element) {
  if (element.type === 'checkbox') return element.defaultChecked;
  if (element.localName === 'select') {
    const options = [...element.options];
    return (options.find((option) => option.defaultSelected) || options[0])?.value ?? '';
  }
  // The browser's own reading of the default: a slider without a value stands in the middle, a colour is black.
  if (element.localName === 'input') {
    const copy = element.cloneNode();
    copy.value = element.defaultValue;
    return convert(element, copy.value);
  }
  return element.localName === 'textarea' ? element.defaultValue : readValue(element);
}

function writeValue(element, value) {
  const toggle = toggleAttribute(element);
  if (toggle) element.setAttribute(toggle, String(value === true));
  else if (element.type === 'checkbox') element.checked = value === true;
  else element.value = value === null ? '' : String(value);
  if (element.type === 'range') syncRange(element);
}

/** @param {{ http: any, ui: any, commands: any, bus: any, config: any, scope?: EventTarget }} services scope: where to listen (the document). */
export function createSave({ http, ui, commands, bus, config, scope = document }) {
  const queues = new WeakMap();
  /** One queue per setting: what the server sees as the same (URL, method, name and payload). */
  const settings = new Map();
  const timers = new WeakMap();
  const shown = new WeakMap();
  /** Controls with a value that is not in the queue yet: the slider's delay is running or the question is open. */
  const deciding = new WeakSet();
  let listening = false;

  function bind(root) {
    if (!listening) {
      listening = true;
      scope.addEventListener('change', onChange);
      scope.addEventListener('click', onClick);
    }
    const elements = root.matches && root.matches(SELECTOR) ? [root] : [];
    for (const element of [...elements, ...root.querySelectorAll(SELECTOR)]) {
      const reason = unsupported(element);
      if (reason) console.warn(`WebLogic: data-wl-save does not support ${reason}; use a form.`, element);
      else queueOf(element);
    }
  }

  const nameOf = (element) => element.getAttribute('data-wl-save-name') || element.getAttribute('name') || 'value';

  function queueOf(element) {
    if (!queues.has(element)) {
      const confirmed = renderedValue(element);
      // A browser may bring back what was chosen before a reload, although it was never saved: show what the server has.
      if (!isPlainButton(element) && element !== document.activeElement && !Object.is(readValue(element), confirmed) && document.readyState !== 'complete')
        writeValue(element, confirmed);
      queues.set(element, join(element, confirmed));
    }
    return queues.get(element);
  }

  /** The queue of the element's setting. */
  function join(element, confirmed) {
    // Settings of a page that is gone are forgotten: a new one starts from what the server rendered.
    for (const [key, setting] of settings) {
      // Controls that were replaced are let go, also while others keep the setting alive.
      setting.elements = setting.elements.filter((other) => other.isConnected);
      if (!setting.queue.busy && !setting.elements.length) settings.delete(key);
    }
    const key = JSON.stringify([element.getAttribute('data-wl-save'), methodOf(element), nameOf(element), payload(element)]);
    let setting = settings.get(key);
    if (!setting) settings.set(key, setting = { queue: createQueue(confirmed), elements: [] });
    else if (!isPlainButton(element)) setting.queue.adopt(confirmed); // a plain button shows nothing of the server's
    setting.elements.push(element);
    return setting.queue;
  }

  function createQueue(confirmed) {
    return createSaveQueue({
      confirmed,
      send: (value, element) => send(element, value),
      apply: (value, { sent, error, from: element }) => {
        // Not over something newer than what was sent, and not over typed text only because saving failed.
        if (isPlainButton(element) || deciding.has(element) || !Object.is(readValue(element), sent) || (error && isText(element))) return;
        writeValue(element, value);
      },
      state: (name, { from, superseded, ...detail }) => show(from, name, detail, superseded)
    });
  }

  function onChange(event) {
    const element = event.target instanceof Element && event.target.matches(SELECTOR) ? event.target : null;
    if (!element || element.localName === 'button' || unsupported(element)) return;
    clearTimeout(timers.get(element));
    const value = readValue(element);
    if (element.type !== 'range') {
      submit(element, value);
      return;
    }
    // Held arrow keys change a slider many times a second.
    deciding.add(element);
    timers.set(element, setTimeout(() => {
      deciding.delete(element);
      submit(element, value);
    }, RANGE_DELAY));
  }

  function onClick(event) {
    const element = event.target instanceof Element ? event.target.closest('button' + SELECTOR) : null;
    if (!element || event.defaultPrevented) return;
    event.preventDefault(); // it is not the form's submit button
    const toggle = toggleAttribute(element);
    if (toggle) {
      queueOf(element); // remembers the state before the click
      element.setAttribute(toggle, String(element.getAttribute(toggle) !== 'true'));
    } else if (queueOf(element).newest(element) || deciding.has(element)) { // a double click
      return;
    }
    submit(element, readValue(element));
  }

  /**
   * Saves the control's value now. Resolves true when it was saved.
   * @param {HTMLElement} element
   */
  function save(element) {
    queueOf(element);
    return submit(element, readValue(element));
  }

  /** Saves `value`, taken when the control changed: until the save starts, the control may change again. */
  async function submit(element, value) {
    const url = element.getAttribute('data-wl-save');
    const queue = queueOf(element);
    const back = () => {
      if (!isPlainButton(element)) writeValue(element, queue.latest);
      return false;
    };
    if (!isLocalUrl(url)) {
      console.warn('WebLogic: data-wl-save must be a local URL', url);
      return back();
    }
    if (typeof element.checkValidity === 'function' && !element.checkValidity()) {
      element.reportValidity();
      return false;
    }
    if (element.hasAttribute('data-wl-confirm')) {
      deciding.add(element);
      const go = await askFirst(element, ui).finally(() => deciding.delete(element));
      if (!go) return back();
    }
    if (!element.dispatchEvent(new CustomEvent('wl:save', { bubbles: true, cancelable: true, detail: { url, value, confirmed: queue.confirmed } }))) return back();
    return queue.save(value, element, { own: isPlainButton(element) });
  }

  const methodOf = (element) => (element.getAttribute('data-wl-method') || 'POST').toUpperCase();

  async function send(element, value) {
    const result = await http.request(element.getAttribute('data-wl-save'), {
      method: methodOf(element),
      json: { ...payload(element), [nameOf(element)]: value },
      headers: { Accept: 'application/json' },
      keepalive: true // a click just before leaving the page still arrives
    });
    // An answer from another place (a sign-in page after a redirect) is not a save.
    const { response, data } = result;
    if (response.redirected || !isSameOrigin(response.url || globalThis.location.href, globalThis.location.origin)) throw new Error(wording(element, 'failed'));
    const answer = data && typeof data === 'object' ? data : {};
    if (answer.ok === false) throw Object.assign(new Error(answer.message || answer.summary || wording(element, 'failed')), { data: answer });
    if (typeof answer.message === 'string' && answer.message) ui.toast(answer.message, 'success');
    if (Array.isArray(answer.commands)) commands.run(answer.commands);
    return typeof answer.value === typeof value ? { value: answer.value } : {};
  }

  function payload(element) {
    const raw = element.getAttribute('data-wl-payload');
    if (!raw) return {};
    try {
      return JSON.parse(raw);
    } catch {
      console.warn('WebLogic: data-wl-payload is not valid JSON');
      return {};
    }
  }

  /** The control's own words (data-wl-save-failed and so on), else the client's. */
  const wording = (element, name) => element.getAttribute('data-wl-save-' + name) || (name === 'failed' ? textOf(config, 'saveFailed') : TEXTS[name]);

  function show(element, name, { value, confirmed, error }, quiet) {
    const kit = component(pageKit(config), 'save');
    const text = wording(element, name);
    const status = (element.closest('[data-wl-field]') || element.parentElement)?.querySelector('[data-wl-save-status]');
    mark(element, kit, name);
    if (status) status.textContent = text;

    clearTimeout(shown.get(element));
    if (name === 'saving') {
      element.setAttribute('aria-busy', 'true'); // not disabled: that would take the focus away
      return;
    }
    element.removeAttribute('aria-busy');
    const detail = { url: element.getAttribute('data-wl-save'), value, confirmed, error };
    // A superseded control shows how it ended, but the control that sent the value has told the person already.
    if (error) {
      if (!quiet) ui.toast(error.problem ? error.problem.detail || error.problem.title : error.data ? error.message : text, 'danger');
    } else {
      if (!quiet) ui.announce(text);
      shown.set(element, setTimeout(() => {
        mark(element, kit, null);
        if (status) status.textContent = '';
      }, SAVED_SHOWN));
    }
    element.dispatchEvent(new CustomEvent(error ? 'wl:save-error' : 'wl:save-success', { bubbles: true, detail }));
    bus.emit(error ? 'save:error' : 'save:done', { element, ...detail });
  }

  function mark(element, kit, name) {
    element.classList.remove(...['saving', 'saved', 'failed'].flatMap((state) => classNames(kit[state])));
    if (name) {
      element.setAttribute('data-wl-save-state', name);
      element.classList.add(...classNames(kit[name]));
    } else {
      element.removeAttribute('data-wl-save-state');
    }
  }

  return { bind, save };
}
