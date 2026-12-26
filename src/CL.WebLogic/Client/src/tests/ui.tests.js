import { createFormExtras } from '../formextras.js';
import { bindRanges } from '../range.js';
import { createUi } from '../ui.js';
import { assert, setHtml, test, tick } from './testkit.js';

/** A kit that differs from the built-in one in every way the format allows. */
const kit = {
  uiKitChain: ['odd', 'base'],
  uiKit: {
    name: 'odd',
    invalid: 'is-bad very',
    invalidField: 'has-bad',
    error: { tag: 'p', class: 'err', attributes: { 'data-tone': 'red', onclick: 'x', 'data-wl-x': '1' } },
    summary: { class: 'sum' },
    variants: { danger: 'v-danger', primary: 'v-primary', info: 'v-info' },
    toast: { container: { tag: 'section', class: 'toasts' }, openClass: 'open', closingClass: 'closing', closeDelay: 20,
      root: { class: 't', children: [{ tag: 'p', slot: 'message', variant: true }, { tag: 'button', slot: 'close', class: 'x' }] } },
    confirm: { openRootClass: 'page-locked', closingClass: 'closing', closeDelay: 10,
      root: { tag: 'dialog', children: [{ tag: 'header', children: [{ tag: 'h2', slot: 'title' }] }, { tag: 'p', slot: 'message' }, { tag: 'button', slot: 'cancel' }, { tag: 'button', slot: 'confirm', variant: true }] } },
    autocomplete: { list: { class: 'menu' }, option: { class: 'item' }, openClass: 'shown', activeClass: 'on' }
  }
};

test('a toast is built from the kit and closes with its transition', async () => {
  const ui = createUi({ config: kit });
  const toast = ui.toast('<b>hi</b>', 'error', { duration: 0 });
  assert.equal(toast.className, 't open');
  assert.equal(toast.querySelector('p').className, 'v-danger');
  assert.equal(toast.querySelector('p').textContent, '<b>hi</b>');
  assert.equal(toast.parentElement.localName, 'section');
  assert.equal(toast.parentElement.getAttribute('aria-live'), 'polite');
  const close = toast.querySelector('button');
  assert.equal(close.getAttribute('aria-label'), 'Close');
  close.click();
  close.click();
  assert.equal(toast.className, 't closing');
  assert.ok(toast.isConnected);
  await tick(60);
  assert.equal(toast.isConnected, false);
  document.querySelector('[data-wl-toasts="odd"]')?.remove();
});

test('errors use the kit and go where the server puts them', (fixture) => {
  setHtml(fixture, '<form><div data-wl-field="a"><span data-wl-control><input name="a"></span><small>help</small></div>'
    + '<div data-wl-field="b"><input type="checkbox" name="b"><div data-wl-error-slot><label>B</label></div></div><div data-wl-field="c"><input name="c"><i></i></div>'
    + '<div data-wl-field="d"><label>D</label><input name="d" data-wl-control="before"></div></form>');
  const form = fixture.querySelector('form');
  const ui = createUi({ config: kit });
  ui.showErrors(form, { a: ['A!'], b: ['B!'], c: ['C!'], d: ['D!'] });
  const error = (name) => form.querySelector(`[data-wl-error="${name}"]`);
  assert.equal(error('a').previousElementSibling.localName, 'span');
  assert.equal(error('b').parentElement.hasAttribute('data-wl-error-slot'), true);
  assert.equal(error('c'), form.querySelector('[data-wl-field="c"]').lastElementChild);
  assert.equal(error('d').nextElementSibling, form.elements.d);
  assert.equal(error('a').localName, 'p');
  assert.equal(error('a').dataset.tone, 'red');
  assert.equal(error('a').hasAttribute('onclick') || error('a').hasAttribute('data-wl-x'), false);
  assert.ok(form.elements.a.matches('.is-bad.very') && form.querySelector('[data-wl-field="a"]').matches('.has-bad'));
  ui.clearErrors(form);
  assert.equal(form.querySelectorAll('.is-bad, .very, .has-bad, [data-wl-error]').length, 0);
});

test('in a form written by hand an error follows its input, and clearing leaves nothing', (fixture) => {
  setHtml(fixture, '<form><label for="m">Mail</label><input id="m" name="m"><label>Pass <input name="p"></label><button>Go</button></form>');
  const form = fixture.querySelector('form');
  const ui = createUi({ config: kit });
  ui.showErrors(form, { m: ['M!'], p: ['P!'] });
  assert.equal(form.elements.m.nextElementSibling.textContent, 'M!');
  assert.equal(form.elements.p.closest('label').nextElementSibling.textContent, 'P!');
  ui.clearErrors(form);
  assert.equal(fixture.querySelectorAll('.has-bad, .is-bad, [data-wl-error]').length, 0);
});

test('the progress bar ends the way it started when navigation changed the kit', () => {
  const config = { uiKitChain: ['bar'], uiKit: { name: 'bar', progress: { bar: 'b', active: 'b-on', done: 'b-off' } } };
  const ui = createUi({ config });
  ui.progress.start();
  const bar = document.querySelector('[data-wl-progress="bar"]');
  assert.equal(bar.className, 'b b-on');
  config.uiKit = null;
  config.uiKitChain = ['plain'];
  ui.progress.done();
  assert.equal(bar.className, 'b b-off');
  bar.remove();
});

test('a form with its own kit is marked with that one', (fixture) => {
  setHtml(fixture, '<form><script type="application/json" data-wl-form-schema>{"kit":{"name":"own","chain":["own"],"invalid":"own-bad","error":{"class":"own-err"}}}</scr' + 'ipt><div data-wl-field="a"><input name="a"></div></form>');
  const form = fixture.querySelector('form');
  const ui = createUi({ config: kit });
  ui.fieldError(form, 'a', 'No');
  assert.equal(form.elements.a.className, 'own-bad');
  assert.equal(form.querySelector('[data-wl-error]').className, 'own-err');
});

test('the confirm dialog answers by button and Escape, and is announced', async () => {
  const ui = createUi({ config: kit });
  const ask = async (act) => {
    const answer = ui.confirm('Delete <it>?', { title: 'Sure', variant: 'danger' });
    await tick();
    const dialog = document.querySelector('dialog[open]');
    assert.ok(dialog.matches(':modal'));
    assert.equal(dialog.getAttribute('role'), 'alertdialog');
    assert.equal(document.getElementById(dialog.getAttribute('aria-labelledby')).textContent, 'Sure');
    assert.equal(document.getElementById(dialog.getAttribute('aria-describedby')).textContent, 'Delete <it>?');
    assert.ok(document.documentElement.classList.contains('page-locked'));
    act(dialog);
    return answer;
  };
  assert.equal(await ask((d) => d.querySelector('.v-danger').click()), true);
  assert.equal(await ask((d) => d.querySelector('button').click()), false);
  assert.equal(await ask((d) => d.dispatchEvent(new Event('cancel', { cancelable: true }))), false);
  const untitled = ui.confirm('No title?');
  await tick();
  assert.equal(document.querySelector('dialog header'), null); // no empty bar
  assert.equal(document.querySelector('dialog').getAttribute('aria-label'), 'No title?');
  document.querySelector('dialog button').click();
  assert.equal(await untitled, false);
  assert.equal(document.querySelector('dialog'), null);
  assert.equal(document.documentElement.classList.contains('page-locked'), false);
});

test('a question whose page goes away is a no, also for a handler that does not close its dialog', async () => {
  const ui = createUi({ config: kit });
  const standard = ui.confirm('Old page?');
  await tick();
  ui.dismiss();
  assert.equal(document.querySelector('dialog'), null);
  assert.equal(document.documentElement.classList.contains('page-locked'), false);
  assert.equal(await standard, false);

  const again = ui.confirm('New page?');
  await tick();
  [...document.querySelectorAll('dialog button')].at(-1).click();
  assert.equal(await again, true);

  ui.use({ confirm: () => new Promise(() => {}) });
  const custom = ui.confirm('?');
  ui.dismiss();
  assert.equal(await custom, false);
});

test('a question that cannot be asked is a no', async () => {
  const error = console.error;
  const logged = [];
  console.error = (e) => logged.push(e);
  try {
    const broken = createUi({ config: { uiKitChain: ['b'], uiKit: { name: 'b', confirm: { root: { tag: 'dialog' } } } } });
    assert.equal(await broken.confirm('?'), false);
    const thrown = createUi({ config: kit });
    thrown.use({ confirm: () => { throw new Error('mine'); } });
    assert.equal(await thrown.confirm('?'), false);
  } finally {
    console.error = error;
  }
  assert.equal(logged.length, 2);
  assert.equal(document.querySelector('dialog'), null);
});

test('handlers replace single methods; the nearest kit wins and the rest stays standard', async () => {
  const ui = createUi({ config: kit });
  const said = [];
  ui.use({ toast: (message) => said.push('all ' + message), announce: (message) => said.push('all ' + message) });
  ui.use({ toast: (message) => said.push('base ' + message), confirm: async () => { said.push('base confirm'); return true; } }, 'base');
  ui.use({ toast(message) { said.push('odd ' + message); this.announce(message); } }, 'odd');
  ui.use({ toast: () => said.push('other') }, 'another');
  ui.toast('x');
  assert.equal(await ui.confirm('?'), true);
  assert.deepEqual(said, ['odd x', 'all x', 'base confirm']);
  const overlay = ui.overlay('t', 'm', 'success', 0);
  assert.ok(overlay.isConnected);
  overlay.remove();
  assert.throws(() => ui.use(null));
  assert.throws(() => ui.use({ tost: () => {} })); // misspelt
  assert.throws(() => ui.setAdapter({}));
  class Mine {
    prefix = 'mine ';
    toast(message) { said.push(this.prefix + message); }
  }
  ui.use(new Mine(), 'odd');
  ui.toast('y');
  assert.equal(said.at(-1), 'mine y');
});

test('suggestions use the kit', async (fixture) => {
  setHtml(fixture, '<form data-wl-form="f"><div data-wl-field="city"><input name="city" id="city" data-wl-autocomplete="cities"></div></form>');
  const http = { request: async () => ({ data: { options: [{ value: 'a', label: 'Aarhus' }, { value: 'b', label: 'Bergen' }] } }) };
  createFormExtras({ http, ui: createUi({ config: kit }), config: { ...kit, basePath: '' } }).attach(fixture.querySelector('form'));
  const input = fixture.querySelector('input');
  const list = fixture.querySelector('ul');
  assert.equal(list.className, 'menu');
  input.value = 'a';
  input.dispatchEvent(new Event('input'));
  await tick(320);
  assert.equal(list.className, 'menu shown');
  input.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown' }));
  assert.deepEqual([...list.children].map((li) => li.className), ['item on', 'item']);
  input.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));
  assert.equal(input.value, 'a');
  assert.equal(list.className, 'menu');
});

test('suggestions open below an input with a prefix, not over it', async (fixture) => {
  setHtml(fixture, '<form data-wl-form="f"><div data-wl-field="u"><div class="wl-input-group" data-wl-input-group><span class="wl-input-group__text">@</span><input class="wl-input" name="u" id="u" data-wl-autocomplete="users"></div></div></form>');
  const http = { request: async () => ({ data: { options: [{ value: 'a', label: 'Ann' }] } }) };
  createFormExtras({ http, ui: createUi(), config: { basePath: '' } }).attach(fixture.querySelector('form'));
  const input = fixture.querySelector('input');
  input.value = 'a';
  input.dispatchEvent(new Event('input'));
  await tick(320);
  const list = fixture.querySelector('ul');
  assert.equal(list.hidden, false);
  assert.ok(list.getBoundingClientRect().top >= input.getBoundingClientRect().bottom - 1);
  assert.ok(getComputedStyle(input).borderTopRightRadius !== '0px', 'the last visible part keeps its corners');
});

test('a slider keeps its CSS variable in step', async (fixture) => {
  setHtml(fixture, '<form><div class="r" data-wl-value-variable="--fill"><input type="range" min="0" max="10" value="5"></div></form>');
  bindRanges(fixture);
  const holder = fixture.querySelector('.r');
  const input = fixture.querySelector('input');
  assert.equal(holder.style.getPropertyValue('--fill'), '0.5');
  input.value = '10';
  input.dispatchEvent(new Event('input', { bubbles: true }));
  assert.equal(holder.style.getPropertyValue('--fill'), '1');
  fixture.querySelector('form').reset();
  await tick(10);
  assert.equal(holder.style.getPropertyValue('--fill'), '0.5');

  setHtml(fixture, '<form><div data-wl-repeater="L"><div data-wl-repeater-items></div><template data-wl-repeater-template><p data-wl-repeater-item><input type="range" name="L[__index__].N" value="25" data-wl-value-variable="--fill"></p></template></div></form>');
  const item = createFormExtras({ http: {}, ui: null, config: {} }).addItem(fixture.querySelector('[data-wl-repeater]'));
  assert.equal(item.querySelector('input').style.getPropertyValue('--fill'), '0.25');
});
