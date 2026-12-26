/**
 * Asks the question in data-wl-confirm (with data-wl-confirm-title, -ok, -cancel and -variant) in the kit's dialog.
 * Resolves true when there is nothing to ask.
 * @param {Element} element
 * @param {{ confirm: (message: string, options: object) => Promise<boolean> }} ui
 */
export function askFirst(element, ui) {
  const message = element.getAttribute('data-wl-confirm');
  if (!message) return Promise.resolve(true);
  const option = (name) => element.getAttribute('data-wl-confirm-' + name) || undefined;
  return ui.confirm(message, { title: option('title'), confirm: option('ok'), cancel: option('cancel'), variant: option('variant') });
}
