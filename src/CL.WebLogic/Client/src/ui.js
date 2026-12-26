/**
 * The UI layer: toasts, overlays, the confirm dialog, field errors, progress and announcements. The standard
 * implementation builds what the UI kit describes; handlers (`ui.use`) replace single methods for what a kit file
 * cannot express, and everything they leave out stays standard.
 */
import { formKit, pageKit } from './kit.js';
import { createStandard } from './standard.js';

const METHODS = ['toast', 'overlay', 'confirm', 'showErrors', 'fieldError', 'clearErrors', 'progressStart', 'progressDone', 'announce'];

/** @param {{ config?: any }} [options] */
export function createUi({ config = {} } = {}) {
  const standard = createStandard(config);
  /** Handlers by kit name, '*' for every kit. */
  const handlers = new Map();
  let resolved = new Map();

  /** The standard UI with the handlers of the kit's chain on top, the nearest kit winning. */
  function implementation(kit) {
    const chain = [...(kit.chain || [kit.name])];
    const key = chain.join(' ');
    if (!resolved.has(key)) {
      const layers = ['*', ...chain.reverse()].map((name) => handlers.get(name)).filter(Boolean);
      resolved.set(key, layers.reduce((base, handler) => Object.assign(Object.create(base), handler), standard));
    }
    return resolved.get(key);
  }
  const page = () => implementation(pageKit(config));
  // Navigation may change the kit between start and done: what started the bar also ends it.
  const progress = [];
  const ofForm = (form) => implementation(formKit(form, config));

  let questions = new AbortController();

  /** A question that cannot be asked, or whose page is gone, is a "no". */
  async function ask(message, options = {}) {
    const { signal } = questions;
    try {
      // A handler may not know the signal: the answer still comes, one task later so that one that does goes first.
      const gone = new Promise((resolve) => signal.addEventListener('abort', () => setTimeout(resolve, 0, false), { once: true }));
      return Boolean(await Promise.race([page().confirm(String(message), { ...options, signal }), gone]));
    } catch (error) {
      console.error(error);
      return false;
    }
  }

  return {
    /**
     * Adds a handler: an object with any of toast, overlay, confirm, showErrors, fieldError, clearErrors, progressStart,
     * progressDone and announce. In them, `this` is the UI with everything the handler does not replace.
     * @param {object} handler
     * @param {string} [kit] The kit it is for (and those that extend it); every kit when left out.
     */
    use(handler, kit = '*') {
      if (!handler || typeof handler !== 'object') throw new TypeError('WebLogic: a UI handler must be an object.');
      // By name, so methods a class instance inherits count too; its own fields come along for `this`.
      const methods = Object.fromEntries(METHODS.filter((name) => typeof handler[name] === 'function').map((name) => [name, handler[name]]));
      if (Object.keys(methods).length === 0) throw new TypeError(`WebLogic: a UI handler needs at least one of ${METHODS.join(', ')}.`);
      handlers.set(kit, { ...handlers.get(kit), ...handler, ...methods });
      resolved = new Map();
    },
    /** Only says what replaced it. */
    setAdapter() {
      throw new Error('WebLogic: ui.setAdapter was removed in 5.2; call ui.use(handler) instead (see "Upgrading to UI kits").');
    },
    /** The standard implementation, for handlers that add to it. */
    standard,
    /** Name of the page's kit. */
    get kit() {
      return pageKit(config).name;
    },
    /** Shows a toast (text only). */
    toast: (message, variant = 'info', options = {}) => page().toast(String(message), variant, options),
    /** Shows a short overlay message. */
    overlay: (title, message, variant = 'success', duration = 2000) => page().overlay(String(title), String(message), variant, duration),
    /** Asks the user; resolves true or false. */
    confirm: ask,
    /** Answers "no" to every open question (the page they belong to is about to be replaced). */
    dismiss() {
      questions.abort();
      questions = new AbortController();
    },
    /** Shows field errors ({ field: [messages] }) and an optional summary. */
    showErrors: (form, errors, summary) => ofForm(form).showErrors(form, errors || {}, summary || ''),
    /** Sets or clears (message null) the error of one field. */
    fieldError: (form, name, message) => ofForm(form).fieldError(form, name, message),
    /** Removes all errors from a form. */
    clearErrors: (form) => ofForm(form).clearErrors(form),
    progress: {
      start: () => {
        progress.push(page());
        progress.at(-1).progressStart();
      },
      done: (failed = false) => (progress.pop() || page()).progressDone(failed)
    },
    /** Announces text to screen readers. */
    announce: (message) => page().announce(String(message))
  };
}
