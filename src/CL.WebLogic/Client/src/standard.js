/** The standard UI: toasts, overlays, the confirm dialog, field errors, progress and announcements, marked up by the UI kit. */
import { el } from './dom.js';
import { buildTree, classNames, close, component, formKit, kitElement, open, pageKit, variantClass } from './kit.js';

/** A stable id for the error element of a field. */
export function errorId(form, name) {
  if (!form.dataset.wlFormKey) form.dataset.wlFormKey = form.id || 'f' + Math.random().toString(36).slice(2, 10);
  return `wl-err-${form.dataset.wlFormKey}-${String(name).replace(/[^\w-]/g, '_')}`;
}

/** Fields of a form with this name. */
export function fieldsNamed(form, name) {
  return [...form.elements].filter((element) => element.name === name);
}

function describe(element, id, add) {
  const ids = new Set((element.getAttribute('aria-describedby') || '').split(/\s+/).filter(Boolean));
  if (add) ids.add(id);
  else ids.delete(id);
  if (ids.size > 0) element.setAttribute('aria-describedby', [...ids].join(' '));
  else element.removeAttribute('aria-describedby');
}

/** The element an error of `field` belongs to. */
const holderOf = (field, form) => field.closest('[data-wl-field]') || field.parentElement || form;

/**
 * Puts an error where the server would: in the field's error slot, right after its control, or last. In a form written by
 * hand, without a [data-wl-field] around the input, it goes right after the input (or the label around it).
 */
function place(holder, error, fields) {
  if (!holder.hasAttribute('data-wl-field') && fields.length === 1) {
    (fields[0].closest('[data-wl-control]') || fields[0].closest('label') || fields[0]).after(error);
    return;
  }
  const slot = holder.querySelector('[data-wl-error-slot]');
  const control = slot ? null : holder.querySelector('[data-wl-control]');
  if (slot) slot.append(error);
  else if (control && control.getAttribute('data-wl-control') === 'before') control.before(error);
  else if (control) control.after(error);
  else holder.append(error);
}

/** Removes an element that has nothing to show, and the elements around it that only held it. */
function removeEmpty(element, root) {
  while (element && element !== root) {
    const parent = element.parentElement;
    element.remove();
    if (!parent || parent.childNodes.length > 0) return;
    element = parent;
  }
}

let dialogs = 0;

/**
 * @param {{ uiKit?: any, uiKitChain?: string[] }} config The page configuration (read on every call: navigation replaces it).
 */
export function createStandard(config) {
  let progressDepth = 0;
  let progress = null;

  /** The page's only element of this kind; made again when the page's kit changed. */
  function region(kind, kit, create) {
    const attribute = `data-wl-${kind}`;
    const existing = document.querySelector(`[${attribute}]`);
    if (existing && existing.getAttribute(attribute) === kit.name) return existing;
    const node = create();
    node.setAttribute(attribute, kit.name);
    if (existing) existing.replaceWith(node);
    else document.body.append(node);
    return node;
  }

  return {
    toast(message, variant, options = {}) {
      const kit = pageKit(config);
      const part = component(kit, 'toast');
      const { root, slots } = buildTree(part.root, { message }, variantClass(kit, part, variant));
      root.setAttribute('aria-atomic', 'true');
      const remove = () => close(root, part, () => root.remove());
      slots.close?.setAttribute('aria-label', 'Close');
      slots.close?.addEventListener('click', remove);
      region('toasts', kit, () => kitElement(part.container, 'div', { role: 'status', 'aria-live': 'polite' })).append(root);
      open(root, part);
      const duration = options.duration ?? 5000;
      if (duration > 0) setTimeout(remove, duration);
      return root;
    },

    overlay(title, message, variant, duration) {
      const kit = pageKit(config);
      const part = component(kit, 'overlay');
      const { root, slots } = buildTree(part.root, { title, message }, variantClass(kit, part, variant));
      root.setAttribute('role', 'alert');
      slots.close?.setAttribute('aria-label', 'Close');
      const remove = () => close(root, part, () => root.remove());
      root.addEventListener('click', remove);
      document.body.append(root);
      open(root, part);
      if (duration > 0) setTimeout(remove, duration);
      return root;
    },

    /** Asks in a modal dialog; resolves true for the confirm button, false for anything else. */
    confirm(message, options = {}) {
      const kit = pageKit(config);
      const part = component(kit, 'confirm');
      const texts = { title: options.title || '', message, confirm: options.confirm || 'OK', cancel: options.cancel || 'Cancel' };
      const { root, slots } = buildTree(part.root, texts, variantClass(kit, part, options.variant || 'primary', 'primary'));
      if (options.signal?.aborted) return Promise.resolve(false);
      if (typeof root.showModal !== 'function') return Promise.resolve(globalThis.confirm(message));

      const id = `wl-dialog-${++dialogs}`;
      slots.message.id = id + '-message';
      root.setAttribute('role', 'alertdialog');
      root.setAttribute('aria-describedby', slots.message.id);
      if (options.title && slots.title) {
        slots.title.id = id + '-title';
        root.setAttribute('aria-labelledby', slots.title.id);
      } else {
        removeEmpty(slots.title, root);
        root.setAttribute('aria-label', message);
      }

      const page = document.documentElement;
      const before = document.activeElement;
      return new Promise((resolve) => {
        let given = false;
        let ended = false;
        const end = () => {
          if (ended) return;
          ended = true;
          options.signal?.removeEventListener('abort', dismiss);
          root.close();
          root.remove();
          page.classList.remove(...classNames(part.openRootClass));
          // The browser gives the focus back on close(), unless the element was replaced meanwhile.
          if (before instanceof HTMLElement && before.isConnected && document.activeElement === document.body) before.focus();
          resolve(given);
        };
        const finish = (answer) => {
          if (root.hasAttribute('data-wl-closing')) return; // the first answer counts
          given = answer;
          close(root, part, end);
        };
        // The page is about to change: no transition to wait for, and an answer already given stays.
        const dismiss = () => end();
        options.signal?.addEventListener('abort', dismiss);
        slots.confirm.addEventListener('click', () => finish(true));
        slots.cancel.addEventListener('click', () => finish(false));
        root.addEventListener('cancel', (event) => { // Escape
          event.preventDefault();
          finish(false);
        });
        document.body.append(root);
        page.classList.add(...classNames(part.openRootClass));
        try {
          root.showModal();
          open(root, part);
        } catch (error) {
          end(); // nothing half-open stays behind
          throw error;
        }
      });
    },

    fieldError(form, name, message) {
      const kit = formKit(form, config);
      const id = errorId(form, name);
      document.getElementById(id)?.remove();
      const fields = fieldsNamed(form, name);
      for (const field of fields) {
        for (const token of classNames(kit.invalid)) field.classList.toggle(token, Boolean(message));
        if (message) field.setAttribute('aria-invalid', 'true');
        else field.removeAttribute('aria-invalid');
        describe(field, id, Boolean(message));
      }
      if (fields.length === 0) return false;
      const holder = holderOf(fields[fields.length - 1], form);
      for (const token of classNames(kit.invalidField)) holder.classList.toggle(token, Boolean(message));
      if (message) place(holder, kitElement(kit.error, 'div', { id, 'data-wl-error': name }, message), fields);
      return true;
    },

    showErrors(form, errors, summary) {
      const kit = formKit(form, config);
      const unplaced = [];
      let first = null;
      for (const [name, messages] of Object.entries(errors)) {
        const text = [].concat(messages).join(' ');
        if (this.fieldError(form, name, text)) first ??= fieldsNamed(form, name)[0];
        else unplaced.push(text);
      }
      const summaryText = [summary, ...unplaced].filter(Boolean).join(' ');
      if (summaryText) {
        const box = kitElement(kit.summary, 'div', { role: 'alert', 'data-wl-error': '' }, summaryText);
        const slot = form.querySelector('[data-wl-form-summary]');
        if (slot) slot.replaceChildren(box);
        else form.prepend(box);
      }
      if (first && typeof first.focus === 'function') first.focus();
    },

    clearErrors(form) {
      const kit = formKit(form, config);
      for (const node of form.querySelectorAll('[data-wl-error]')) node.remove();
      for (const field of form.querySelectorAll('[aria-invalid="true"]')) {
        field.removeAttribute('aria-invalid');
        field.classList.remove(...classNames(kit.invalid));
        holderOf(field, form).classList.remove(...classNames(kit.invalidField));
        describe(field, errorId(form, field.name), false);
      }
    },

    progressStart() {
      progressDepth++;
      const kit = pageKit(config);
      const part = component(kit, 'progress');
      const bar = region('progress', kit, () => el('div', { class: part.bar, 'aria-hidden': 'true' }));
      bar.classList.remove(...classNames(part.done), ...classNames(part.failed));
      bar.classList.add(...classNames(part.active));
      progress = { bar, part };
    },

    progressDone(failed) {
      progressDepth = Math.max(0, progressDepth - 1);
      if (progressDepth > 0) return;
      if (!progress) return;
      const { bar, part } = progress; // the page's kit may have changed since
      bar.classList.remove(...classNames(part.active));
      bar.classList.add(...classNames(failed ? part.failed : part.done));
    },

    announce(message) {
      const live = region('announcer', { name: '' }, () => el('div', { class: 'wl-announcer wl-sr-only', 'aria-live': 'polite', 'aria-atomic': 'true' }));
      live.textContent = '';
      setTimeout(() => {
        live.textContent = message;
      }, 50);
    }
  };
}
