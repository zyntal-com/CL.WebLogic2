/**
 * A request refused because the sign-in is too old (RequireRecentSignIn): 401 with
 * `WWW-Authenticate: WebLogic error="reauthentication_required"`. Every one publishes `auth:reauthenticate`
 * ({ url, returnUrl, confirmUrl, background }) on the bus. With the server's client.redirectOnReauthentication the
 * person is then taken to confirmUrl, unless a handler calls preventDefault() or the request was made by itself
 * (a timed refresh, a check while typing).
 */
import { isLocalUrl } from './url.js';

const CHALLENGE = /(^|,)\s*WebLogic\s[^,]*reauthentication_required/i;

/**
 * The page's own address as a return URL: without the base path, which the server adds again.
 * @param {{ pathname: string, search: string, hash: string }} location
 * @param {string} [basePath]
 */
export function returnAddress(location, basePath = '') {
  let path = location.pathname;
  if (basePath && (path === basePath || path.startsWith(basePath + '/'))) path = path.slice(basePath.length) || '/';
  const address = path + location.search + location.hash;
  return isLocalUrl(address) ? address : '/';
}

/**
 * @param {{ bus: any, config: any, navigate: (url: string) => any, location?: () => any }} services
 */
export function createReauthentication({ bus, config, navigate, location = () => globalThis.location }) {
  /**
   * Looks at a refused request of this site.
   * @param {{ status: number, header: (name: string) => string | null, url: string, background?: boolean }} refused
   */
  return function refused({ status, header, url, background = false }) {
    if (status !== 401 || !CHALLENGE.test(header('WWW-Authenticate') || '')) return;
    const returnUrl = returnAddress(location(), config.basePath);
    // Only a path on this site, whatever the header says.
    const path = header('X-WebLogic-Reauthenticate');
    const confirmUrl = isLocalUrl(path) ? path + (path.includes('?') ? '&' : '?') + 'returnUrl=' + encodeURIComponent(returnUrl) : null;
    const proceed = bus.emit('auth:reauthenticate', { url, returnUrl, confirmUrl, background });
    if (proceed !== false && config.reauthRedirect === true && !background && confirmUrl) navigate(confirmUrl);
  };
}
