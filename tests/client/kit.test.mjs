import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { PLAIN_KIT, classNames, component, kitAttributes, pageKit, variantClass } from '../../src/CL.WebLogic/Client/src/kit.js';
import { position } from '../../src/CL.WebLogic/Client/src/range.js';

test('the built-in kit is the same as plain.uikit.json', () => {
  const file = JSON.parse(readFileSync(new URL('../../src/CL.WebLogic/UiKits/Kits/plain.uikit.json', import.meta.url), 'utf8'));
  const element = (value) => (typeof value === 'string' ? { class: value } : value);
  assert.deepEqual(PLAIN_KIT, {
    name: file.name,
    chain: [file.name],
    invalid: file.form.invalid,
    invalidField: file.form.invalidField ?? '',
    error: element(file.form.parts.error),
    summary: element(file.form.parts.summary),
    toast: { ...file.ui.toast, container: element(file.ui.toast.container) },
    overlay: file.ui.overlay,
    confirm: file.ui.confirm,
    autocomplete: { ...file.ui.autocomplete, list: element(file.ui.autocomplete.list) },
    progress: file.ui.progress
  });
});

test('a page without a kit uses the built-in one', () => {
  assert.equal(pageKit({}), PLAIN_KIT);
  assert.equal(pageKit({ uiKit: null, uiKitChain: ['plain'] }), PLAIN_KIT);
  assert.deepEqual(pageKit({ uiKit: { name: 'x' }, uiKitChain: ['x', 'plain'] }).chain, ['x', 'plain']);
});

test('parts a kit leaves out come from the built-in kit', () => {
  assert.equal(component({ toast: null }, 'toast'), PLAIN_KIT.toast);
  const own = { root: { slot: 'message' } };
  assert.equal(component({ toast: own }, 'toast'), own); // its own tree: nothing of plain leaks in
  assert.deepEqual(component({ toast: { container: { class: 'c' } } }, 'toast').root, PLAIN_KIT.toast.root);
});

test('variants: error is danger, unknown is the fallback, the part wins over the kit', () => {
  const kit = { variants: { danger: 'k-danger', info: 'k-info', primary: 'k-primary' } };
  assert.equal(variantClass(kit, {}, 'error'), 'k-danger');
  assert.equal(variantClass(kit, {}, 'constructor'), 'k-info');
  assert.equal(variantClass(kit, {}, 'nope', 'primary'), 'k-primary');
  assert.equal(variantClass(kit, { variants: { danger: 'p-danger' } }, 'danger'), 'p-danger');
  assert.equal(variantClass(kit, { variants: { danger: '' } }, 'danger'), '');
  assert.equal(variantClass({}, {}, 'success'), '');
});

test('only role, switch and data-* attributes come from a kit', () => {
  assert.deepEqual(kitAttributes({ role: 'alert', switch: true, 'data-x': '1', 'data-wl-action': '/x', onclick: 'x', href: '/', style: 'x', id: 'x', 'aria-live': 'x' }),
    { role: 'alert', switch: true, 'data-x': '1' });
  assert.deepEqual(kitAttributes(undefined), {});
  assert.deepEqual(classNames(' a  b '), ['a', 'b']);
  assert.deepEqual(classNames(undefined), []);
});

test('slider positions', () => {
  assert.equal(position('50', '', ''), 0.5);
  assert.equal(position('15', '10', '20'), 0.5);
  assert.equal(position('0', '-10', '10'), 0.5);
  assert.equal(position('99', '0', '10'), 1);
  assert.equal(position('5', '10', '10'), 0);
});
