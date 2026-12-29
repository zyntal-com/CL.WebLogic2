/**
 * Partial page navigation: same-origin link clicks inside a page with [data-wl-shell] fetch the
 * next page and swap only the shell's content, the title and the managed head nodes
 * ([data-wl-head]). Scripts in swapped HTML are never run — modules are re-mounted instead.
 * Anything unusual (other origin, non-HTML, a download, another layout, a script or stylesheet
 * this document has not loaded, network error) falls back to a normal page load. The layout is the
 * shell's data-wl-layout, or else the server's "layout" in wl-config.
 *
 * Nothing here writes to a Trusted Types sink except the parse of the fetched page, which goes
 * through the client's `weblogic` policy.
 */
import { parseConfig, readConfig } from './core.js';
import { defuse, isExecutableScript, trustedHtml } from './dom.js';

/**
 * True when a click on link should be handled by partial navigation.
 * @param {HTMLAnchorElement | null} link
 * @param {MouseEvent} event
 * @param {{ origin: string, pathname: string, search: string }} location
 */
export function shouldIntercept(link, event, location) {
  if (!link || event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return false;
  if (link.hasAttribute('download') || (link.target && link.target !== '_self')) return false;
  if (link.closest('[data-wl-nav="off"]') || /(^|\s)external(\s|$)/.test(link.getAttribute('rel') || '')) return false;
  const href = link.getAttribute('href');
  if (!href || href.startsWith('#')) return false;
  let url;
  try {
    url = new URL(link.href, location.origin);
  } catch {
    return false;
  }
  if (url.origin !== location.origin || (url.protocol !== 'http:' && url.protocol !== 'https:')) return false;
  return !(url.hash && url.pathname === location.pathname && url.search === location.search);
}

/**
 * True when two shells belong to the same layout: their data-wl-layout attributes, or else the
 * "layout" (outermost template) the server wrote into each document's wl-config.
 * @param {Element} shell
 * @param {Element} incoming
 * @param {{ layout?: string | null }} currentConfig
 * @param {{ layout?: string | null }} nextConfig
 */
export function sameLayout(shell, incoming, currentConfig, nextConfig) {
  const current = shell.getAttribute('data-wl-layout') ?? (currentConfig && currentConfig.layout) ?? '';
  const next = incoming.getAttribute('data-wl-layout') ?? (nextConfig && nextConfig.layout) ?? '';
  return current === next;
}

/**
 * The absolute URLs of the executable scripts in root (`src` resolved against baseUrl).
 * @param {ParentNode} root
 * @param {string} baseUrl
 */
export function scriptUrls(root, baseUrl) {
  return [...root.querySelectorAll('script[src]')].filter(isExecutableScript).map((script) => resolve(script.getAttribute('src'), baseUrl));
}

/**
 * The absolute URLs of the stylesheets in head that the swap does not manage (no data-wl-head).
 * @param {ParentNode} head
 * @param {string} baseUrl
 */
export function stylesheetUrls(head, baseUrl) {
  return [...head.querySelectorAll('link[rel~="stylesheet"][href]')]
    .filter((link) => !link.hasAttribute('data-wl-head'))
    .map((link) => resolve(link.getAttribute('href'), baseUrl));
}

function resolve(url, baseUrl) {
  try {
    return new URL(url, baseUrl).href;
  } catch {
    return String(url);
  }
}

/**
 * The CSP nonce a response was sent with, or null.
 * @param {string | null | undefined} policy The Content-Security-Policy header(s).
 */
export function policyNonce(policy) {
  // The nonce that applies to style blocks: style-src-elem, then style-src, then default-src.
  const directives = String(policy || '').split(/[;,]/).map((d) => d.trim().split(/\s+/));
  for (const name of ['style-src-elem', 'style-src', 'default-src']) {
    const directive = directives.find((d) => d[0].toLowerCase() === name);
    if (!directive) continue;
    const match = directive.map((token) => /^'nonce-([A-Za-z0-9+/_=-]+)'$/.exec(token)).find(Boolean);
    return match ? match[1] : null;
  }
  return null;
}

/**
 * Re-labels the style blocks the fetched response authorised (its nonce) with this document's
 * nonce, so the document's policy accepts them. Anything else keeps what it had and stays blocked.
 * @param {ParentNode} root
 * @param {string | null} from The fetched response's nonce.
 * @param {string | null} to This document's nonce.
 */
export function adoptNonce(root, from, to) {
  if (!from || !to) return;
  for (const style of root.querySelectorAll('style[nonce]')) {
    if (style.getAttribute('nonce') !== from) continue;
    // The nonce goes into the element's internal slot only: an attribute would show this document's nonce to
    // anything that reads the fetched document (navigate:end) or matches attributes with CSS.
    style.setAttribute('nonce', '');
    style.nonce = to;
  }
}

/**
 * The URL without its fragment: two history entries with the same value are the same page
 * (moving between them is an in-page anchor jump, not a navigation).
 * @param {string} url
 */
export function pageUrl(url) {
  const hash = String(url).indexOf('#');
  return hash < 0 ? String(url) : String(url).slice(0, hash);
}

/** A fragment id; a malformed escape ("#%E0") is used as written instead of throwing. */
function decodeHash(fragment) {
  try {
    return decodeURIComponent(fragment);
  } catch {
    return fragment;
  }
}

/**
 * @param {{ bus: any, ui: any, config: any, beforeSwap: (shell: Element) => void, afterSwap: (shell: Element) => void,
 *           onConfig: (config: object) => void }} services
 */
export function createNavigation({ bus, ui, config, beforeSwap, afterSwap, onConfig }) {
  let enabled = false;
  let controller = null;
  // What this document has run: a swapped-out <script> stays loaded.
  const loaded = new Set();
  let nonce = null;
  // The page the shell shows now (without the fragment): Back over an anchor jump stays on it.
  let current = null;

  /** Enables navigation when the page has a shell. */
  function start() {
    if (enabled || config.navigation === false || !document.querySelector('[data-wl-shell]')) return;
    enabled = true;
    for (const url of scriptUrls(document, document.baseURI)) loaded.add(url);
    nonce = document.querySelector('script[nonce], style[nonce]')?.nonce || null;
    // On window, so it runs after every handler on the page: their preventDefault() wins.
    globalThis.addEventListener('click', (event) => {
      const link = event.target instanceof Element ? event.target.closest('a[href]') : null;
      if (!shouldIntercept(link, event, globalThis.location)) return;
      event.preventDefault();
      navigate(link.href);
    });
    current = pageUrl(globalThis.location.href);
    globalThis.addEventListener('popstate', (event) => {
      if (!event.state || !event.state.wl) return;
      // Only the fragment changed (Back after an in-page #anchor click): the page is already here,
      // and fetching it again would lose what the visitor typed.
      if (pageUrl(globalThis.location.href) === current) {
        controller?.abort(); // a page this history step left behind must not swap in now
        const hash = globalThis.location.hash;
        const anchor = hash.length > 1 ? document.getElementById(decodeHash(hash.slice(1))) : null;
        anchor?.scrollIntoView();
        return;
      }
      navigate(globalThis.location.href, { history: 'none', scroll: false });
    });
    history.replaceState({ ...(history.state || {}), wl: true }, '');
  }

  /** A normal page load; a back/forward step must not add a history entry. */
  function load(url, options) {
    if (options.history === 'none') globalThis.location.replace(url);
    else globalThis.location.assign(url);
  }

  /** True when the next page needs a script or stylesheet that only a page load would bring. */
  function needsAssets(next, baseUrl) {
    const scripts = new Set([...loaded, ...scriptUrls(document, document.baseURI)]);
    const styles = new Set(stylesheetUrls(document.head, document.baseURI));
    return scriptUrls(next, baseUrl).some((url) => !scripts.has(url)) || stylesheetUrls(next.head, baseUrl).some((url) => !styles.has(url));
  }

  /**
   * Navigates to url (partially when possible). Resolves true when the shell was swapped.
   * @param {string} url
   * @param {{ replace?: boolean, history?: 'push' | 'none', scroll?: boolean, external?: boolean,
   *           focus?: (shell: Element) => HTMLElement | null }} [options]
   *   external: true to allow another site (otherwise such a URL is ignored).
   *   focus: the element of the new page to focus instead of its heading.
   */
  async function navigate(url, options = {}) {
    const target = new URL(url, globalThis.location.href);
    // Only web pages: a javascript: or data: URL would run in this page.
    if (target.protocol !== 'http:' && target.protocol !== 'https:') return false;
    // Another site only when the caller says so: a URL from data could otherwise send visitors anywhere.
    if (target.origin !== globalThis.location.origin && options.external !== true) return false;
    if (!enabled || target.origin !== globalThis.location.origin) {
      globalThis.location.assign(target.href);
      return false;
    }

    controller?.abort();
    controller = new AbortController();
    bus.emit('navigate:start', { url: target.href });
    ui.progress.start();
    let failed = false;
    try {
      const response = await fetch(target.href, {
        headers: { 'X-Requested-With': 'WebLogic', 'X-WebLogic-Navigate': '1', Accept: 'text/html' },
        credentials: 'same-origin',
        signal: controller.signal
      });
      const finalUrl = new URL(response.url || target.href);
      if (!(response.headers.get('Content-Type') || '').includes('text/html') || finalUrl.origin !== globalThis.location.origin
        || /^\s*attachment/i.test(response.headers.get('Content-Disposition') || '')) {
        load(finalUrl.href, options);
        return false;
      }

      const next = new DOMParser().parseFromString(trustedHtml(await response.text()), 'text/html');
      const unloaded = needsAssets(next, finalUrl.href); // before defuse drops the scripts
      defuse(next);
      const shell = document.querySelector('[data-wl-shell]');
      const incoming = next.querySelector('[data-wl-shell]');
      if (unloaded || !shell || !incoming || !sameLayout(shell, incoming, config, readConfig(next))) {
        load(finalUrl.href, options);
        return false;
      }

      adoptNonce(next, policyNonce(response.headers.get('Content-Security-Policy')), nonce);
      beforeSwap(shell);
      updateHead(next);
      // Nodes are moved, never cloned: a cloned <script> data block loses its "parsed" text, and
      // inserting it then counts as a Trusted Types violation. appendChild adopts them.
      shell.replaceChildren(...incoming.childNodes);

      const address = finalUrl.pathname + finalUrl.search + (finalUrl.hash || target.hash);
      if (options.history !== 'none') history[options.replace ? 'replaceState' : 'pushState']({ wl: true }, '', address);
      current = pageUrl(globalThis.location.href);
      afterSwap(shell);
      settle(shell, target.hash, options.scroll !== false, options.focus);
      // document: the rest of the fetched page (inert; shell and head nodes have moved), for parts outside the shell.
      bus.emit('navigate:end', { url: address, shell, status: response.status, document: next });
      return true;
    } catch (error) {
      if (error && error.name === 'AbortError') return false;
      failed = true;
      bus.emit('navigate:error', { url: target.href, error });
      load(target.href, options);
      return false;
    } finally {
      ui.progress.done(failed);
    }
  }

  function updateHead(next) {
    document.title = next.title;
    for (const node of document.head.querySelectorAll('[data-wl-head]')) node.remove();
    for (const node of next.head.querySelectorAll('[data-wl-head]')) {
      if (node.tagName === 'SCRIPT' && isExecutableScript(node)) continue;
      document.head.append(node);
    }
    const nextConfig = next.getElementById('wl-config');
    const currentConfig = document.getElementById('wl-config');
    if (nextConfig && currentConfig) {
      // The element is replaced: assigning a script's text is a Trusted Types sink.
      currentConfig.replaceWith(nextConfig);
      onConfig(parseConfig(nextConfig.textContent));
    }
  }

  function settle(shell, hash, scroll, focus) {
    if (scroll) {
      const anchor = hash ? document.getElementById(decodeHash(hash.slice(1))) : null;
      if (anchor) anchor.scrollIntoView();
      else globalThis.scrollTo(0, 0);
    }
    let focusTarget = focus?.(shell);
    if (!focusTarget) {
      focusTarget = shell.querySelector('h1') || shell;
      if (!focusTarget.hasAttribute('tabindex')) focusTarget.setAttribute('tabindex', '-1');
    }
    focusTarget.focus({ preventScroll: true });
    ui.announce(document.title);
  }

  return {
    start,
    navigate,
    get enabled() {
      return enabled;
    }
  };
}
