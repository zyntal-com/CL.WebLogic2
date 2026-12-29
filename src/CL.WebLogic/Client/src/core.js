/**
 * Configuration and the event bus.
 * The server writes the configuration as JSON into <script type="application/json" id="wl-config">.
 */

/** Defaults for every configuration value. */
export const defaultConfig = Object.freeze({
  version: '0.0.0',
  basePath: '',
  csrfHeader: 'X-CSRF-Token',
  csrfField: '__wl_csrf',
  csrfUrl: '/_weblogic/csrf',
  navigation: true,
  reauthRedirect: false,
  debug: false,
  realtime: null,
  flash: null,
  texts: null
});

/** The client's own failure messages in English; the page configuration's `texts` replaces single ones. */
export const defaultTexts = Object.freeze({
  saveFailed: 'Not saved',
  timeout: 'The request timed out.',
  failed: 'Something went wrong. Please try again.',
  actionFailed: 'The action failed.',
  dashboardReloaded: 'This dashboard was changed elsewhere and has been reloaded.',
  dashboardFailed: 'The dashboard could not be saved.',
  passkeyFailed: 'The passkey could not be used.',
  networkError: 'Network error',
  requestFailed: 'Request failed ({status})'
});

/**
 * @param {{ texts?: Record<string, string> | null } | null | undefined} config Read on every call: navigation replaces it.
 * @param {keyof typeof defaultTexts} key
 * @returns {string}
 */
export function textOf(config, key) {
  const own = config?.texts?.[key];
  return typeof own === 'string' && own ? own : defaultTexts[key];
}

const FLASH_VARIANTS = ['success', 'info', 'warning', 'danger'];

/**
 * The one-shot message the server carried to this page (a form posted without the client), or null.
 * @param {{ flash?: unknown } | null | undefined} config
 * @returns {{ message: string, variant: string } | null}
 */
export function takeFlash(config) {
  const flash = config ? config.flash : null;
  if (config) config.flash = null;
  if (!flash || typeof flash !== 'object' || typeof flash.message !== 'string' || !flash.message) return null;
  return { message: flash.message, variant: FLASH_VARIANTS.includes(flash.variant) ? flash.variant : 'info' };
}

/**
 * Parses configuration JSON; anything invalid falls back to the defaults.
 * @param {string | null | undefined} text
 */
export function parseConfig(text) {
  if (!text) return { ...defaultConfig };
  try {
    const value = JSON.parse(text);
    return value && typeof value === 'object' && !Array.isArray(value) ? { ...defaultConfig, ...value } : { ...defaultConfig };
  } catch {
    return { ...defaultConfig };
  }
}

/**
 * Reads the configuration from a document.
 * @param {Document | null | undefined} doc
 */
export function readConfig(doc) {
  const element = doc ? doc.getElementById('wl-config') : null;
  return parseConfig(element ? element.textContent : '');
}

/** A small typed event bus on top of EventTarget. */
export class Bus {
  #target = new EventTarget();

  /**
   * Subscribes; returns a function that unsubscribes.
   * @param {string} type
   * @param {(detail: any, event: CustomEvent) => void} handler
   */
  on(type, handler) {
    const listener = (event) => handler(event.detail, event);
    this.#target.addEventListener(type, listener);
    return () => this.#target.removeEventListener(type, listener);
  }

  /**
   * Subscribes for one event.
   * @param {string} type
   * @param {(detail: any) => void} handler
   */
  once(type, handler) {
    const off = this.on(type, (detail) => {
      off();
      handler(detail);
    });
    return off;
  }

  /**
   * Publishes an event; false when a handler called preventDefault() on it.
   * @param {string} type
   * @param {any} [detail]
   */
  emit(type, detail) {
    return this.#target.dispatchEvent(new CustomEvent(type, { detail, cancelable: true }));
  }
}
