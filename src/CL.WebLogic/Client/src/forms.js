/**
 * Ajax forms: <form data-wl-form>. Client-side validation from the embedded schema
 * (<script type="application/json" data-wl-form-schema>), a double-submit guard, upload
 * progress for file fields, and handling of the server's form result
 * ({ ok, errors, summary, message, redirect, commands, data, step }). Conditional fields,
 * repeaters, autocomplete and remote validation come from formextras.js.
 */
import { textOf } from './core.js';
import { readJson, setBusy } from './dom.js';
import { HttpError, normalizeErrors, parseProblem, readBody } from './http.js';
import { createFormExtras, isHidden } from './formextras.js';
import { isLocalUrl, isSameOrigin } from './url.js';
import { defaultMessages, validateAll, validateField } from './validation.js';

/**
 * Collects form values: name → string, or string[] when a name repeats; files as File objects.
 * @param {HTMLFormElement} form
 */
export function readFormValues(form) {
  const values = {};
  for (const [name, value] of new FormData(form)) {
    // Own properties only: a field named "__proto__" or "constructor" is just a field.
    const next = Object.hasOwn(values, name) ? [].concat(values[name], value) : value;
    Object.defineProperty(values, name, { value: next, enumerable: true, writable: true, configurable: true });
  }
  return values;
}

/**
 * The URL of a GET (or HEAD) submit: the form's values replace the action's query string, as a
 * browser does; a file field contributes its file name. The CSRF field is left out: a token never
 * goes into a URL.
 * @param {string} url
 * @param {FormData} data
 * @param {string} baseUrl
 * @param {string} [csrfField]
 */
export function queryUrl(url, data, baseUrl, csrfField) {
  const target = new URL(url, baseUrl);
  const query = new URLSearchParams();
  for (const [name, value] of data) {
    if (name === csrfField) continue;
    query.append(name, typeof value === 'string' ? value : value.name);
  }
  target.search = query.toString();
  return target.href;
}

/** What relative URLs resolve against: the document's base URL, as fetch and XMLHttpRequest do. */
const documentBase = () => globalThis.document?.baseURI || globalThis.location.href;

/** True when url, resolved like fetch resolves it, is on this site. */
function onThisSite(url) {
  try {
    return isSameOrigin(new URL(url, documentBase()).href, globalThis.location.origin);
  } catch {
    return false;
  }
}

/**
 * @param {{ http: any, ui: any, commands: any, bus: any, navigate: (url: string) => any, config: any,
 *           mount?: (root: Element) => void, unmount?: (root: Element) => void }} services
 */
export function createForms({ http, ui, commands, bus, navigate, config, mount, unmount }) {
  const bound = new WeakSet();

  const extras = createFormExtras({ http, ui, config, mount, unmount });
  const schemaOf = (form) => readJson(form, 'script[type="application/json"][data-wl-form-schema]') || { fields: [] };
  const messagesOf = (schema) => ({ ...defaultMessages, ...(schema.messages || {}) });

  /** Enhances every form[data-wl-form] in root. */
  function bind(root) {
    const forms = root.matches && root.matches('form[data-wl-form]') ? [root] : [];
    forms.push(...root.querySelectorAll('form[data-wl-form]'));
    for (const form of forms) attach(form);
  }

  function attach(form) {
    // A filter form navigates (filterforms.js).
    if (bound.has(form) || form.hasAttribute('data-wl-filter')) return;
    bound.add(form);
    if (form.getAttribute('data-wl-validate') !== 'native') form.noValidate = true;
    extras.attach(form);

    form.addEventListener('submit', (event) => {
      event.preventDefault();
      submit(form, event.submitter || null);
    });
    if (form.getAttribute('data-wl-live') === 'off') return;
    form.addEventListener('focusout', (event) => {
      const name = event.target && event.target.name;
      if (validateNamed(form, name, false) === null) remoteCheck(form, name);
    });
    form.addEventListener('input', (event) => validateNamed(form, event.target && event.target.name, true));
  }

  /** Re-checks one field; onlyIfInvalid limits it to clearing errors while typing. */
  function validateNamed(form, name, onlyIfInvalid) {
    if (!name || name === config.csrfField || isHidden(form, name)) return undefined;
    const schema = schemaOf(form);
    const field = (schema.fields || []).find((f) => f.name === name);
    if (!field) return undefined;
    const element = form.elements.namedItem(name);
    const invalid = element && (element.getAttribute ? element.getAttribute('aria-invalid') === 'true' : false);
    if (onlyIfInvalid && !invalid) return undefined;
    const values = readFormValues(form);
    const error = validateField(field, values[name], values, messagesOf(schema));
    ui.fieldError(form, name, error);
    return error;
  }

  /** Server-side check of fields marked remote (after the local rules passed). */
  function remoteCheck(form, name) {
    const field = (schemaOf(form).fields || []).find((f) => f.name === name);
    if (field && field.remote && form.elements.namedItem(name)?.value) extras.remoteValidate(form, name);
  }

  /**
   * Validates on the client; shows and returns the errors.
   * @param {HTMLFormElement} form
   */
  function validate(form) {
    const schema = schemaOf(form);
    const visible = { ...schema, fields: (schema.fields || []).map((f) => (isHidden(form, f.name) ? { ...f, visible: false } : f)) };
    const errors = validateAll(visible, readFormValues(form), messagesOf(schema));
    ui.clearErrors(form);
    if (Object.keys(errors).length > 0) ui.showErrors(form, errors);
    return errors;
  }

  /**
   * Submits a form (validation, CSRF, progress, result handling). Resolves with the result or null.
   * @param {HTMLFormElement} form
   * @param {HTMLElement | null} [submitter]
   */
  async function submit(form, submitter = null) {
    if (form.dataset.wlBusy === '1') return null; // double-submit guard
    const skipValidation = submitter && submitter.hasAttribute('formnovalidate');
    if (!skipValidation && Object.keys(validate(form)).length > 0) {
      bus.emit('form:invalid', { form });
      return null;
    }
    const proceed = form.dispatchEvent(new CustomEvent('wl:form-submit', { bubbles: true, cancelable: true }));
    if (!proceed) return null;

    let data;
    try {
      data = new FormData(form, submitter || undefined);
    } catch {
      data = new FormData(form);
    }
    const action = (submitter && submitter.getAttribute('formaction')) || form.getAttribute('action') || globalThis.location.href;
    const method = ((submitter && submitter.getAttribute('formmethod')) || form.getAttribute('method') || 'post').toUpperCase();
    const bodyless = method === 'GET' || method === 'HEAD';
    // The CSRF token only ever goes to this site, like every other request (http.js).
    if (config.csrfField && !onThisSite(action)) data.delete(config.csrfField);

    form.dataset.wlBusy = '1';
    setBusy(form, true);
    ui.progress.start();
    let url = action;
    try {
      // GET and HEAD carry no body: the values go into the query string instead.
      if (bodyless) url = queryUrl(action, data, documentBase(), config.csrfField);
      const { data: result, url: answeredBy, page } = !bodyless && hasFiles(form)
        ? await upload(form, url, method, data)
        : await http.request(url, { method, form: bodyless ? undefined : data, headers: { Accept: 'application/json' }, key: 'form:' + action })
          .then((r) => ({ data: r.data, url: (r.response && r.response.url) || url, page: method === 'GET' && isPage(r) }));
      // A GET form answered with a page (a search on a page route) goes there, as without the client.
      if (page && onThisSite(answeredBy)) {
        await navigate(answeredBy + (answeredBy.includes('#') ? '' : new URL(url, documentBase()).hash));
        return result;
      }
      // Commands (which can swap HTML in) only come from this site, like widget fragments.
      handleResult(form, result, onThisSite(answeredBy));
      return result;
    } catch (error) {
      handleError(form, error);
      return null;
    } finally {
      delete form.dataset.wlBusy;
      setBusy(form, false);
      ui.progress.done();
    }
  }

  function handleResult(form, result, trusted) {
    const r = result && typeof result === 'object' ? result : {};
    ui.clearErrors(form);
    if (r.ok === false) {
      ui.showErrors(form, normalizeErrors(r.errors), typeof r.summary === 'string' ? r.summary : r.message);
      bus.emit('form:error', { form, result: r });
      return;
    }
    if (typeof r.message === 'string' && r.message) ui.toast(r.message, 'success');
    if (trusted && Array.isArray(r.commands)) commands.run(r.commands);
    if (form.hasAttribute('data-wl-reset')) form.reset();
    bus.emit('form:success', { form, result: r });
    form.dispatchEvent(new CustomEvent('wl:form-success', { bubbles: true, detail: r }));
    if (isLocalUrl(r.redirect)) navigate(r.redirect);
  }

  function handleError(form, error) {
    if (error && error.name === 'AbortError') return; // cancelled on purpose (a newer submit replaced it)
    if (error instanceof HttpError) {
      const errors = error.problem.errors;
      ui.showErrors(form, errors, Object.keys(errors).length > 0 ? error.problem.title : error.problem.detail || error.problem.title);
    } else if (error && error.name === 'TimeoutError') {
      ui.toast(textOf(config, 'timeout'), 'warning');
    } else {
      ui.toast(textOf(config, 'failed'), 'danger');
    }
    bus.emit('form:error', { form, error });
  }

  /** XMLHttpRequest upload with progress (fetch has no upload progress). */
  async function upload(form, url, method, data) {
    // The token only ever goes to this site, like every other request (http.js).
    const token = onThisSite(url) ? await http.csrfToken() : null;
    const progress = form.querySelector('progress[data-wl-form-progress]');
    return new Promise((resolve, reject) => {
      const xhr = new XMLHttpRequest();
      xhr.open(method, url);
      xhr.setRequestHeader('X-Requested-With', 'WebLogic');
      xhr.setRequestHeader('Accept', 'application/json');
      if (token) xhr.setRequestHeader(config.csrfHeader, token);
      xhr.upload.addEventListener('progress', (event) => {
        if (!event.lengthComputable) return;
        if (progress) {
          progress.max = event.total;
          progress.value = event.loaded;
        }
        bus.emit('form:progress', { form, loaded: event.loaded, total: event.total });
      });
      xhr.addEventListener('load', async () => {
        const response = new Response(xhr.responseText, { status: xhr.status, headers: { 'Content-Type': xhr.getResponseHeader('Content-Type') || '' } });
        const body = await readBody(response);
        if (xhr.status >= 200 && xhr.status < 300) resolve({ data: body, url: xhr.responseURL || url });
        else {
          if (onThisSite(url) && onThisSite(xhr.responseURL || url)) {
            http.refused?.({ status: xhr.status, header: (name) => xhr.getResponseHeader(name), url });
          }
          reject(new HttpError(xhr.status, parseProblem(xhr.status, body, config), null, body));
        }
      });
      xhr.addEventListener('error', () => reject(new HttpError(0, parseProblem(0, null, config), null)));
      xhr.addEventListener('abort', () => reject(new DOMException('Upload aborted', 'AbortError')));
      xhr.send(data);
    });
  }

  return { bind, submit, validate, readValues: readFormValues, refresh: extras.refresh, addItem: extras.addItem };
}

/** A document: a doctype or <html> first, after white space and comments only. */
const DOCUMENT_START = /^\uFEFF?\s*(?:<!--(?:(?!-->)[\s\S])*-->\s*)*<(?:!doctype\s+html|html[\s/>])/i;

/** True for a whole HTML page (not JSON, not a fragment, not a snippet). */
export function isPage({ data, response }) {
  const headers = response?.headers;
  return Boolean(headers) && (headers.get('Content-Type') || '').includes('text/html') && headers.get('X-WebLogic-Fragment') !== '1'
    && typeof data === 'string' && DOCUMENT_START.test(data);
}

/** @param {HTMLFormElement} form */
function hasFiles(form) {
  return [...form.querySelectorAll('input[type="file"]')].some((input) => input.files && input.files.length > 0);
}
