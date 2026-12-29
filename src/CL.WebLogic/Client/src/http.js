/**
 * fetch wrapper: CSRF tokens for same-origin unsafe requests, timeouts, keyed requests, ProblemDetails.
 * A keyed GET/HEAD cancels the previous keyed GET/HEAD in flight (a stale read is worthless); other
 * methods with a key wait for the previous one instead, because the server may already have acted on it.
 */
import { textOf } from './core.js';
import { isSameOrigin } from './url.js';

const KEEPALIVE_BYTES = 60000;
const SAFE_METHODS = new Set(['GET', 'HEAD', 'OPTIONS']);
/** Methods whose keyed requests replace (abort) each other; every other keyed request is queued. */
const REPLACEABLE_METHODS = new Set(['GET', 'HEAD']);

/**
 * A non-2xx response; `problem` is the parsed ProblemDetails (or a stand-in), `data` the parsed body as it came
 * (JSON or text), for APIs whose errors have another shape.
 */
export class HttpError extends Error {
  /**
   * @param {number} status
   * @param {{ title: string, detail: string, type: string, status: number, errors: Record<string, string[]> }} problem
   * @param {Response | null} response
   * @param {unknown} [data]
   */
  constructor(status, problem, response, data = null) {
    super(problem.detail || problem.title || `HTTP ${status}`);
    this.name = 'HttpError';
    this.status = status;
    this.problem = problem;
    this.response = response;
    this.data = data;
  }
}

/**
 * Normalizes validation errors to { field: [messages] }.
 * @param {unknown} errors
 * @returns {Record<string, string[]>}
 */
export function normalizeErrors(errors) {
  const result = {};
  if (!errors || typeof errors !== 'object' || Array.isArray(errors)) return result;
  for (const [field, value] of Object.entries(errors)) {
    const messages = (Array.isArray(value) ? value : [value]).filter((m) => typeof m === 'string' && m.length > 0);
    if (messages.length > 0) Object.defineProperty(result, field, { value: messages, enumerable: true, writable: true, configurable: true });
  }
  return result;
}

/**
 * Builds a problem object from a response body (ProblemDetails JSON or anything else).
 * @param {number} status
 * @param {unknown} data
 * @param {{ texts?: Record<string, string> | null }} [config] For the title when the body has none.
 */
export function parseProblem(status, data, config) {
  const body = data && typeof data === 'object' ? /** @type {Record<string, unknown>} */ (data) : {};
  const text = (value) => (typeof value === 'string' ? value : '');
  return {
    status,
    type: text(body.type),
    title: text(body.title) || (status === 0 ? textOf(config, 'networkError') : textOf(config, 'requestFailed').replace('{status}', String(status))),
    // `message` is the common non-ProblemDetails field ({ error, message }).
    detail: text(body.detail) || text(body.message),
    errors: normalizeErrors(body.errors)
  };
}

/**
 * Creates the HTTP client.
 * @param {{ config: { basePath: string, csrfHeader: string, csrfUrl: string }, fetchImpl?: typeof fetch, origin?: string,
 *           baseUrl?: string, onRefused?: (refused: object) => void }} options baseUrl: what relative URLs resolve against
 * (document.baseURI, like fetch). onRefused: told of every non-2xx answer of this site (see reauth.js).
 */
export function createHttp({ config, fetchImpl, origin, baseUrl, onRefused }) {
  const doFetch = fetchImpl || ((...args) => globalThis.fetch(...args));
  const siteOrigin = origin || (globalThis.location ? globalThis.location.origin : 'http://localhost');
  const base = () => baseUrl || globalThis.document?.baseURI || siteOrigin;
  /** key → { controller, replaceable } of the keyed request in flight. */
  const inflight = new Map();
  /** key → the settled-or-not tail of the queued (non-GET) requests with that key. */
  const queues = new Map();
  /** Bytes of the keepalive bodies on their way: browsers refuse more than 64 KiB of them together. */
  let keptAlive = 0;
  let token = null;
  let pending = null;

  /** The CSRF token (fetched once from csrfUrl, refreshed on demand). */
  function csrfToken(refresh = false) {
    if (token && !refresh) return Promise.resolve(token);
    if (pending && !refresh) return pending;
    pending = doFetch(config.basePath + config.csrfUrl, {
      credentials: 'same-origin',
      headers: { 'X-Requested-With': 'WebLogic', Accept: 'application/json' }
    })
      .then(async (response) => {
        const data = await readBody(response);
        if (!response.ok || !data || typeof data.token !== 'string') throw new HttpError(response.status, parseProblem(response.status, data, config), response, data);
        token = data.token;
        return token;
      })
      .finally(() => {
        pending = null;
      });
    return pending;
  }

  /**
   * Sends a request. Resolves with { response, data, status, headers } for 2xx; rejects with HttpError otherwise.
   * @param {string} url
   * @param {{ method?: string, headers?: HeadersInit, body?: BodyInit, json?: unknown, form?: FormData | URLSearchParams,
   *           key?: string, timeout?: number, signal?: AbortSignal, retryCsrf?: boolean, keepalive?: boolean,
   *           background?: boolean }} [options] background: the page asked, not the person.
   */
  function request(url, options = {}) {
    const method = (options.method || 'GET').toUpperCase();
    const key = options.key;
    if (!key || REPLACEABLE_METHODS.has(method)) return send(url, options, method);
    // A write is never cancelled by the next one with its key: it waits for it instead.
    const previous = queues.get(key) || Promise.resolve();
    const result = previous.then(() => send(url, options, method));
    const tail = result.then(() => {}, () => {});
    queues.set(key, tail);
    tail.then(() => {
      if (queues.get(key) === tail) queues.delete(key);
    });
    return result;
  }

  async function send(url, options, method) {
    // fetch resolves a relative URL against the document's base URL, so the origin check does too.
    const sameOrigin = isSameOrigin(resolve(url, base()), siteOrigin);
    const headers = new Headers(options.headers || {});
    if (sameOrigin) headers.set('X-Requested-With', 'WebLogic');
    if (!headers.has('Accept')) headers.set('Accept', 'application/json, text/html;q=0.9, */*;q=0.1');

    let body = options.body;
    if (options.json !== undefined) {
      body = JSON.stringify(options.json);
      headers.set('Content-Type', 'application/json');
    } else if (options.form) {
      body = options.form;
    }

    const key = options.key;
    const replaceable = REPLACEABLE_METHODS.has(method);
    if (key && replaceable) {
      const previous = inflight.get(key);
      if (previous && previous.replaceable) previous.controller.abort();
    }
    const controller = new AbortController();
    const entry = { controller, replaceable };
    if (key) inflight.set(key, entry);
    const signals = [controller.signal];
    if (options.signal) signals.push(options.signal);
    if (options.timeout !== 0) signals.push(AbortSignal.timeout(options.timeout ?? 30000));
    const signal = signals.length === 1 ? signals[0] : AbortSignal.any(signals);

    // The token is only ever sent to this site.
    const needsToken = !SAFE_METHODS.has(method) && sameOrigin;
    const size = options.keepalive && typeof body === 'string' ? new TextEncoder().encode(body).length : 0;
    const keepalive = Boolean(options.keepalive) && (typeof body === 'string' || !body) && keptAlive + size <= KEEPALIVE_BYTES;
    if (keepalive) keptAlive += size;
    const attempt = async (refresh) => {
      if (needsToken) headers.set(config.csrfHeader, await csrfToken(refresh));
      return doFetch(url, { method, headers, body, signal, credentials: 'same-origin', ...(keepalive ? { keepalive } : {}) });
    };

    try {
      let response = await attempt(false);
      if (response.status === 403 && needsToken && options.retryCsrf !== false && !(body instanceof ReadableStream)) {
        response = await attempt(true); // the token may have rotated (sign-in, sign-out)
      }
      const data = await readBody(response);
      if (!response.ok) {
        if (sameOrigin && (!response.url || isSameOrigin(response.url, siteOrigin))) {
          onRefused?.({ status: response.status, header: (name) => response.headers.get(name), url, background: Boolean(options.background) });
        }
        throw new HttpError(response.status, parseProblem(response.status, data, config), response, data);
      }
      return { response, data, status: response.status, headers: response.headers };
    } finally {
      if (keepalive) keptAlive -= size;
      if (key && inflight.get(key) === entry) inflight.delete(key);
    }
  }

  return {
    request,
    csrfToken,
    /** For requests made outside request() (uploads): { status, header, url } of a refused request of this site. */
    refused: onRefused,
    /** Replaces the cached token (e.g. from a freshly rendered page). */
    setToken(value) {
      token = typeof value === 'string' && value.length > 0 ? value : null;
    },
    get: (url, options) => request(url, { ...options, method: 'GET' }),
    post: (url, json, options) => request(url, { ...options, method: 'POST', json }),
    /** Cancels the in-flight request with this key (a queued write still runs when its turn comes). */
    abort(key) {
      inflight.get(key)?.controller.abort();
    }
  };
}

function resolve(url, baseUrl) {
  try {
    return new URL(url, baseUrl).href;
  } catch {
    return String(url);
  }
}

/** Reads JSON (by content type) or text. */
export async function readBody(response) {
  if (response.status === 204 || response.status === 304) return null;
  const type = response.headers.get('Content-Type') || '';
  if (type.includes('json')) {
    try {
      return await response.json();
    } catch {
      return null;
    }
  }
  return response.text();
}
