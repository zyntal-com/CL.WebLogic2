/**
 * UI kits in the browser: which kit a page or form uses, and how its element trees become DOM. A kit is data (checked
 * by the server); text always goes through text nodes and the elements are allowlisted here again.
 */
import { el, readJson } from './dom.js';

/** The built-in kit; the server sends no kit when the site uses it. Same content as UiKits/Kits/plain.uikit.json (a test compares them). */
export const PLAIN_KIT = {
  name: 'plain',
  chain: ['plain'],
  invalid: 'wl-invalid',
  invalidField: '',
  error: { class: 'wl-field-error' },
  summary: { class: 'wl-form-summary' },
  toast: {
    container: { class: 'wl-toasts' },
    variants: {
      success: 'wl-toast--success', info: 'wl-toast--info', warning: 'wl-toast--warning',
      danger: 'wl-toast--danger', primary: 'wl-toast--primary', secondary: 'wl-toast--secondary'
    },
    root: {
      class: 'wl-toast', variant: true, children: [
        { tag: 'span', class: 'wl-toast__text', slot: 'message' },
        { tag: 'button', class: 'wl-toast__close', slot: 'close', text: '×' }
      ]
    }
  },
  overlay: {
    variants: {
      success: 'wl-overlay--success', info: 'wl-overlay--info', warning: 'wl-overlay--warning',
      danger: 'wl-overlay--danger', primary: 'wl-overlay--primary', secondary: 'wl-overlay--secondary'
    },
    root: {
      class: 'wl-overlay', variant: true, children: [
        { class: 'wl-overlay__box', children: [
          { tag: 'strong', class: 'wl-overlay__title', slot: 'title' },
          { tag: 'p', slot: 'message' }
        ] }
      ]
    }
  },
  confirm: {
    variants: { primary: 'wl-button--primary', danger: 'wl-button--danger' },
    root: {
      tag: 'dialog', class: 'wl-dialog', children: [
        { tag: 'h2', class: 'wl-dialog__title', slot: 'title' },
        { tag: 'p', class: 'wl-dialog__message', slot: 'message' },
        { class: 'wl-actions wl-dialog__actions', children: [
          { tag: 'button', class: 'wl-button', slot: 'cancel' },
          { tag: 'button', class: 'wl-button', slot: 'confirm', variant: true }
        ] }
      ]
    }
  },
  autocomplete: { list: { class: 'wl-autocomplete' } },
  progress: { bar: 'wl-progress', active: 'wl-progress--active', done: 'wl-progress--done', failed: 'wl-progress--failed' }
};

const TAGS = new Set(['div', 'span', 'p', 'section', 'article', 'header', 'footer', 'strong', 'em', 'b', 'i', 'small', 'h2', 'h3', 'h4', 'h5', 'h6', 'button', 'dialog', 'ul', 'li']);
const VARIANTS = new Set(['success', 'info', 'warning', 'danger', 'primary', 'secondary']);

/** The class names of a kit value ('a b' → ['a', 'b']). */
export const classNames = (value) => String(value || '').split(/\s+/).filter(Boolean);

/** Only what a kit may set: role, switch and data-* (never data-wl-*, handlers, ids or URLs). */
export function kitAttributes(attributes) {
  return Object.fromEntries(Object.entries(attributes || {})
    .filter(([name]) => name === 'role' || name === 'switch' || (/^data-[a-z0-9-]+$/.test(name) && !name.startsWith('data-wl-'))));
}

/** The kit of the page. */
export function pageKit(config) {
  return config && config.uiKit ? { ...config.uiKit, chain: config.uiKitChain || [config.uiKit.name] } : PLAIN_KIT;
}

const formKits = new WeakMap();

/** The kit of a form: its own when it uses another one than the page ("kit" in its schema block). */
export function formKit(form, config) {
  if (!formKits.has(form)) {
    const schema = typeof form.querySelector === 'function' ? readJson(form, 'script[data-wl-form-schema]') : null;
    formKits.set(form, schema && schema.kit && typeof schema.kit === 'object' ? schema.kit : null);
  }
  return formKits.get(form) || pageKit(config);
}

/** A part of the kit, or the built-in one when the kit does not have it. */
export function component(kit, name) {
  const own = kit[name];
  const plain = PLAIN_KIT[name];
  if (!own) return plain || {};
  return plain && plain.root && !own.root ? { ...plain, ...own } : own;
}

/** The class of a variant; 'error' is 'danger', anything unknown is the fallback. */
export function variantClass(kit, part, variant, fallback = 'info') {
  const asked = variant === 'error' ? 'danger' : variant;
  const name = VARIANTS.has(asked) ? asked : fallback;
  return part.variants?.[name] ?? kit.variants?.[name] ?? '';
}

/** Creates the element of a kit part; `attributes` are the library's own and win. */
export function kitElement(part, tag, attributes, ...children) {
  const name = part && TAGS.has(part.tag) ? part.tag : tag;
  return el(name, { ...kitAttributes(part?.attributes), class: [part?.class, attributes?.class], ...withoutClass(attributes) }, ...children);
}

function withoutClass(attributes) {
  const { class: _, ...rest } = attributes || {};
  return rest;
}

/**
 * Builds an element tree. Returns its root and the elements by slot.
 * @param {any} tree
 * @param {Record<string, string>} texts Text of the slots.
 * @param {string} variant The variant's class, put on the elements marked with it.
 */
export function buildTree(tree, texts, variant) {
  const slots = {};
  const build = (node) => {
    const button = node.slot === 'close' || node.slot === 'confirm' || node.slot === 'cancel';
    const element = kitElement(node, button ? 'button' : 'div', { class: node.variant ? variant : null, type: button ? 'button' : null },
      node.slot in texts ? texts[node.slot] : null,
      node.text ? el('span', { 'aria-hidden': 'true' }, node.text) : null,
      (node.children || []).map(build));
    if (node.slot) slots[node.slot] = element;
    return element;
  };
  const root = build(tree);
  return { root, slots };
}

/** Adds the kit's "open" class once the element is in the page, so its transition runs. */
export function open(element, part) {
  if (!part.openClass) return;
  element.getBoundingClientRect(); // the starting state has to be rendered once
  element.classList.add(...classNames(part.openClass));
}

/** Runs the kit's closing transition, then `done` (once). */
export function close(element, part, done) {
  if (element.hasAttribute('data-wl-closing')) return;
  element.setAttribute('data-wl-closing', '');
  element.classList.remove(...classNames(part.openClass));
  element.classList.add(...classNames(part.closingClass));
  if (part.closeDelay > 0) setTimeout(done, part.closeDelay);
  else done();
}
