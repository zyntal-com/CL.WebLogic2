/**
 * DOM helpers. Untrusted data only ever becomes text nodes or attribute values (el, setText);
 * parseHtml / swap are for HTML rendered by this site's server, and drop executable scripts.
 */

/** Script types that never execute (JSON data blocks); every other type is treated as code. */
export const INERT_SCRIPT_TYPES = new Set(['application/json', 'application/ld+json', 'text/template']);

/** True when a script element would run (or change how modules load) if inserted. */
export const isExecutableScript = (script) => !INERT_SCRIPT_TYPES.has((script.getAttribute('type') || '').trim().toLowerCase().split(';')[0].trim());
const URL_ATTRIBUTES = new Set(['href', 'src', 'action', 'formaction', 'xlink:href', 'poster', 'data', 'ping', 'background']);
/**
 * Elements that act on the page without script: a base URL, a refresh/CSP/cookie meta, plugins.
 * The CSP blocks plugins and most bases, but not every site keeps the default CSP.
 */
const ACTIVE_ELEMENTS = 'base, meta[http-equiv], object, embed, applet';
/** SVG animation that can rewrite a link to javascript: after the attributes were checked. */
const LINK_ANIMATIONS = new Set(['href', 'xlink:href']);

/** @param {ParentNode} root @param {string} selector */
export const qs = (root, selector) => root.querySelector(selector);

/** @param {ParentNode} root @param {string} selector */
export const qsa = (root, selector) => [...root.querySelectorAll(selector)];

/**
 * False for javascript:, vbscript: and data: URLs (whitespace and control characters ignored).
 * @param {unknown} value
 */
export function isSafeUrlValue(value) {
  const normalized = String(value).replace(/[\u0000- ]/g, '').toLowerCase();
  return !/^(javascript|vbscript|data):/.test(normalized);
}

/**
 * Creates an element. Children that are not nodes become text. Event-handler attributes and
 * srcdoc (a whole document, scripts included) are refused, unsafe URLs in URL attributes are dropped.
 * @param {string} tag
 * @param {Record<string, any> | null} [attributes]
 * @param {...any} children
 */
export function el(tag, attributes, ...children) {
  const node = document.createElement(tag);
  for (const [key, value] of Object.entries(attributes || {})) {
    if (value === null || value === undefined || value === false) continue;
    if (/^on/i.test(key)) throw new Error(`WebLogic: '${key}' is not allowed; use addEventListener.`);
    if (key.toLowerCase() === 'srcdoc') throw new Error(`WebLogic: '${key}' is not allowed; load the frame from a URL.`);
    if (key === 'class') node.className = Array.isArray(value) ? value.filter(Boolean).join(' ') : String(value);
    else if (key === 'dataset') Object.assign(node.dataset, value);
    else if (key === 'text') node.textContent = String(value);
    else if (URL_ATTRIBUTES.has(key.toLowerCase()) && !isSafeUrlValue(value)) continue;
    else node.setAttribute(key, value === true ? '' : String(value));
  }
  append(node, children);
  return node;
}

/**
 * Appends children (nodes as-is, everything else as text).
 * @param {Node} node
 * @param {any[]} children
 */
export function append(node, children) {
  for (const child of children.flat(Infinity)) {
    if (child === null || child === undefined || child === false) continue;
    node.appendChild(child instanceof Node ? child : document.createTextNode(String(child)));
  }
  return node;
}

/** The Trusted Types policy name the server lists in its CSP (`trusted-types weblogic`). */
export const TRUSTED_TYPES_POLICY = 'weblogic';
let trustedTypesPolicy;

/**
 * Wraps server-rendered markup for an HTML sink. With Trusted Types (the CSP's
 * `require-trusted-types-for 'script'`), only this policy may feed innerHTML / DOMParser; the
 * markup is then made inert by {@link defuse} before it reaches the page.
 * @param {string} html
 */
export function trustedHtml(html) {
  const factory = globalThis.trustedTypes;
  if (!factory || typeof factory.createPolicy !== 'function') return String(html);
  trustedTypesPolicy ??= factory.createPolicy(TRUSTED_TYPES_POLICY, { createHTML: (value) => value });
  return trustedTypesPolicy.createHTML(String(html));
}

/**
 * Removes what could run from parsed markup: executable scripts (JSON data blocks stay), inline
 * event handlers (on*), javascript:/vbscript:/data: URLs in URL attributes, srcdoc documents,
 * base / meta http-equiv / plugin elements and SVG animations of links. Nested
 * &lt;template&gt; contents are defused too (selectors do not reach inside them, and their
 * content may be cloned into the page later, as repeaters do).
 * @param {ParentNode} root
 */
export function defuse(root) {
  for (const template of root.querySelectorAll('template')) defuse(template.content);
  for (const script of root.querySelectorAll('script')) {
    if (isExecutableScript(script)) script.remove();
  }
  for (const node of root.querySelectorAll(ACTIVE_ELEMENTS)) node.remove();
  for (const node of root.querySelectorAll('animate, set')) {
    if (LINK_ANIMATIONS.has((node.getAttribute('attributeName') || '').trim().toLowerCase())) node.remove();
  }
  for (const node of root.querySelectorAll('*')) {
    for (const attribute of [...node.attributes]) {
      const name = attribute.name.toLowerCase();
      if (name.startsWith('on') || name === 'srcdoc' || (URL_ATTRIBUTES.has(name) && !isSafeUrlValue(attribute.value))) node.removeAttribute(attribute.name);
    }
  }
  return root;
}

/**
 * Parses server-rendered HTML into an inert fragment (see {@link defuse}).
 * @param {string} html
 */
export function parseHtml(html) {
  const template = document.createElement('template');
  template.innerHTML = trustedHtml(html); // server-rendered markup only; template content is inert
  defuse(template.content);
  return template.content;
}

/**
 * Puts server-rendered HTML into the page; returns the inserted elements.
 * @param {Element} target
 * @param {string} html
 * @param {'inner' | 'outer' | 'append' | 'prepend' | 'before' | 'after'} [mode]
 */
export function swap(target, html, mode = 'inner') {
  const fragment = parseHtml(html);
  const inserted = [...fragment.children];
  switch (mode) {
    case 'outer': target.replaceWith(fragment); break;
    case 'append': target.append(fragment); break;
    case 'prepend': target.prepend(fragment); break;
    case 'before': target.before(fragment); break;
    case 'after': target.after(fragment); break;
    default: target.replaceChildren(fragment); break;
  }
  return inserted;
}

/**
 * Reads a JSON data block (<script type="application/json">).
 * @param {ParentNode} root
 * @param {string} selector
 */
export function readJson(root, selector) {
  const script = root.querySelector(selector);
  if (!script) return null;
  try {
    return JSON.parse(script.textContent || '');
  } catch {
    return null;
  }
}

/**
 * Marks an element busy: aria-busy, and disables it (or its submit buttons for forms).
 * @param {HTMLElement} element
 * @param {boolean} busy
 */
export function setBusy(element, busy) {
  if (busy) element.setAttribute('aria-busy', 'true');
  else element.removeAttribute('aria-busy');
  const targets = element instanceof HTMLFormElement
    ? element.querySelectorAll('button[type="submit"], button:not([type]), input[type="submit"]')
    : [element];
  for (const target of targets) {
    if (busy) {
      if (!target.disabled) {
        target.dataset.wlDisabledByBusy = '1';
        target.disabled = true;
      }
    } else if (target.dataset.wlDisabledByBusy) {
      delete target.dataset.wlDisabledByBusy;
      target.disabled = false;
    }
  }
}
