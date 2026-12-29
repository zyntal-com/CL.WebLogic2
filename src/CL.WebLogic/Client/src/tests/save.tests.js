import { Bus } from '../core.js';
import { createSave } from '../save.js';
import { el, parseHtml } from '../dom.js';
import { assert, test, tick } from './testkit.js';

const ok = (data = null) => ({ data, response: { url: location.href, redirected: false } });

/** One module instance per test in its own element; its events do not reach the page's runtime, which listens too. */
function setup(fixture, html, answer = async () => ok(), config = {}) {
  const url = '/save-test';
  const scope = el('div');
  scope.append(parseHtml(html.replaceAll('URL', url)));
  fixture.append(scope);
  for (const type of ['change', 'click']) fixture.addEventListener(type, (event) => event.stopPropagation());
  const sent = [];
  const toasts = [];
  const said = [];
  const http = { request: (_, options) => {
    sent.push(options);
    return answer(options, sent.length);
  } };
  const ui = { toast: (message, variant) => toasts.push(`${variant}: ${message}`), announce: (message) => said.push(message), confirm: async () => ui.answer, answer: true };
  const save = createSave({ http, ui, commands: { run: () => {} }, bus: new Bus(), config, scope });
  save.bind(scope);
  return { sent, toasts, said, ui, save, control: scope.querySelector('[data-wl-save]'), controls: [...scope.querySelectorAll('[data-wl-save]')] };
}
const change = (control) => control.dispatchEvent(new Event('change', { bubbles: true }));

test('a switch saves true and false at once', async (fixture) => {
  const { sent, said, control, toasts } = setup(fixture, '<div data-wl-field="s"><input type="checkbox" role="switch" name="on" data-wl-save="URL" data-wl-payload="{&quot;id&quot;:7}"><span data-wl-save-status></span></div>',
    async () => { await tick(10); return ok(); });
  const events = [];
  fixture.addEventListener('wl:save-success', (e) => events.push(e.detail.value));
  control.focus();
  control.click();
  await tick();
  assert.equal(control.dataset.wlSaveState, 'saving');
  assert.equal(control.getAttribute('aria-busy'), 'true');
  assert.equal(control.disabled, false);
  assert.equal(document.activeElement, control);
  assert.equal(fixture.querySelector('[data-wl-save-status]').textContent, 'Saving…');
  await tick(40);
  assert.deepEqual(sent[0].json, { id: 7, on: true });
  assert.equal(sent[0].method, 'POST');
  assert.equal(sent[0].keepalive, true);
  assert.equal(control.dataset.wlSaveState, 'saved');
  assert.equal(control.hasAttribute('aria-busy'), false);
  assert.deepEqual(said, ['Saved']);
  assert.deepEqual(events, [true]);
  assert.equal(toasts.length, 0);
});

test('a refused save goes back without saving again', async (fixture) => {
  for (const answer of [async () => { throw Object.assign(new Error('x'), { problem: { detail: 'Not allowed', title: 't' } }); }, async () => ok({ ok: false, message: 'Not allowed' })]) {
    const { sent, toasts, control } = setup(fixture, '<input type="checkbox" checked name="on" data-wl-save="URL">', answer);
    control.click();
    await tick(10);
    assert.equal(control.checked, true);
    assert.equal(control.dataset.wlSaveState, 'failed');
    assert.deepEqual(toasts, ['danger: Not allowed']);
    assert.equal(sent.length, 1);
  }
});

test('an answer from another page is not a save', async (fixture) => {
  const { control } = setup(fixture, '<input type="checkbox" name="on" data-wl-save="URL">', async () => ({ data: '<html>', response: { url: location.href, redirected: true } }));
  control.click();
  await tick(10);
  assert.equal(control.checked, false);
  assert.equal(control.dataset.wlSaveState, 'failed');
});

test('a slider sends numbers, waits for held keys and keeps the newest value', async (fixture) => {
  let release;
  const { sent, control } = setup(fixture, '<input type="range" min="0" max="100" value="10" name="level" data-wl-save="URL">',
    (_, count) => (count === 1 ? new Promise((resolve) => { release = () => resolve(ok()); }) : Promise.resolve(ok())));
  for (const value of ['20', '30', '40']) {
    control.value = value;
    change(control);
  }
  await tick(320);
  assert.deepEqual(sent.map((s) => s.json), [{ level: 40 }]);
  control.value = '50';
  change(control);
  await tick(300);
  control.value = '60';
  change(control);
  await tick(300);
  assert.equal(sent.length, 1);
  release();
  await tick(10);
  assert.deepEqual(sent.map((s) => s.json.level), [40, 60]);
  assert.equal(control.dataset.wlSaveState, 'saved');
});

test('toggle buttons flip their state, plain buttons ignore a second click', async (fixture) => {
  const toggle = setup(fixture, '<button aria-pressed="false" name="pin" data-wl-save="URL">Pin</button>', async () => { throw new Error('offline'); });
  toggle.control.click();
  assert.equal(toggle.control.getAttribute('aria-pressed'), 'true');
  await tick(10);
  assert.equal(toggle.control.getAttribute('aria-pressed'), 'false');
  assert.deepEqual(toggle.sent[0].json, { pin: true });

  const plain = setup(fixture, '<button name="run" value="now" data-wl-save="URL">Run</button>', async () => { await tick(20); return ok(); });
  plain.control.click();
  await tick();
  plain.control.click();
  await tick(60);
  assert.deepEqual(plain.sent.map((s) => s.json), [{ run: 'now' }]);
});

test('asking first, invalid values and wl:save can stop a save', async (fixture) => {
  const asked = setup(fixture, '<input type="checkbox" name="on" data-wl-save="URL" data-wl-confirm="Sure?">');
  asked.ui.answer = false;
  asked.control.click();
  await tick(10);
  assert.equal(asked.control.checked, false);
  assert.equal(asked.sent.length, 0);

  const invalid = setup(fixture, '<input type="number" max="5" value="1" name="n" data-wl-save="URL">');
  invalid.control.value = '9';
  change(invalid.control);
  await tick(10);
  assert.equal(invalid.sent.length, 0);

  const stopped = setup(fixture, '<select name="s" data-wl-save="URL"><option value="a">A<option value="b" selected>B</select>');
  fixture.addEventListener('wl:save', (e) => e.preventDefault(), { once: true });
  stopped.control.value = 'a';
  change(stopped.control);
  await tick(10);
  assert.equal(stopped.control.value, 'b');
  assert.equal(stopped.sent.length, 0);
});

/** A request that is answered when the test says so. */
const deferred = () => {
  const waiting = [];
  const answer = () => new Promise((resolve, reject) => waiting.push({ ok: () => resolve(ok()), fail: () => reject(new Error('no')) }));
  return { waiting, answer };
};

test('a save started from an event of the last one is sent', async (fixture) => {
  for (const [type, failing] of [['wl:save-success', false], ['wl:save-error', true]]) {
    const { sent, save, control } = setup(fixture, '<select name="s" data-wl-save="URL"><option>a<option>b<option>c</select>',
      async (_, count) => { if (failing && count === 1) throw new Error('no'); return ok(); });
    control.addEventListener(type, () => {
      control.value = 'c';
      save.save(control);
    }, { once: true });
    control.value = 'b';
    change(control);
    await tick(20);
    assert.deepEqual(sent.map((s) => s.json.s), ['b', 'c']);
    assert.equal(control.value, 'c');
    assert.equal(control.dataset.wlSaveState, 'saved');
  }
});

test('declining the question while an earlier save runs shows what is being saved', async (fixture) => {
  const { waiting, answer } = deferred();
  const { ui, sent, control } = setup(fixture, '<button role="switch" aria-checked="false" name="on" data-wl-save="URL" data-wl-confirm="Sure?">On</button>', answer);
  control.click();
  await tick();
  ui.answer = false;
  control.click();
  await tick();
  assert.equal(control.getAttribute('aria-checked'), 'true');
  waiting[0].ok();
  await tick(10);
  assert.equal(control.getAttribute('aria-checked'), 'true');
  assert.equal(sent.length, 1);
});

test('a slider moved while an earlier value fails still saves the new one', async (fixture) => {
  const { waiting, answer } = deferred();
  const { sent, control } = setup(fixture, '<input type="range" min="0" max="10" value="1" name="n" data-wl-save="URL">', answer);
  control.value = '5';
  change(control);
  await tick(290);
  control.value = '9';
  change(control);
  waiting[0].fail();
  await tick(20);
  assert.equal(control.value, '9');
  await tick(290);
  waiting[1].ok();
  await tick(10);
  assert.deepEqual(sent.map((s) => s.json.n), [5, 9]);
  assert.equal(control.value, '9');
});

test('text is never taken away: not what was typed meanwhile, not what could not be saved', async (fixture) => {
  const { waiting, answer } = deferred();
  const { control } = setup(fixture, '<textarea name="t" data-wl-save="URL">a</textarea>', answer);
  control.value = 'first';
  change(control);
  control.value = 'first and more';
  waiting[0].fail();
  await tick(10);
  assert.equal(control.value, 'first and more');
  assert.equal(control.dataset.wlSaveState, 'failed');
  change(control);
  await tick();
  waiting[1].fail();
  await tick(10);
  assert.equal(control.value, 'first and more');
});

test('only local URLs and supported controls', async (fixture) => {
  const { sent, save, control } = setup(fixture, '<input type="checkbox" name="on" data-wl-save="https://evil.example/">');
  control.checked = true;
  assert.equal(await save.save(control), false);
  assert.equal(control.checked, false);
  assert.equal(sent.length, 0);
});

/** An answer function whose requests are answered one by one by the test. */
function held() {
  const waiting = [];
  const answer = () => new Promise((resolve, reject) => waiting.push({ resolve: () => resolve(ok()), reject }));
  return { waiting, answer };
}

test('two controls of one setting send in the order they were used', async (fixture) => {
  const { waiting, answer } = held();
  const { sent, controls: [first, second] } = setup(fixture,
    '<input type="checkbox" name="on" data-wl-save="URL"><input type="checkbox" name="on" data-wl-save="URL">', answer);
  first.click();
  second.click();
  first.click();
  await tick();
  assert.equal(sent.length, 1, 'one request at a time, whichever control asked');
  waiting[0].resolve();
  await tick(10);
  // The newest choice (off) goes last; the one in between was never needed.
  assert.deepEqual(sent.map((s) => s.json), [{ on: true }, { on: false }]);
  waiting[1].resolve();
  await tick(10);
  assert.equal(first.checked, false);
  assert.equal(first.dataset.wlSaveState, 'saved');
  assert.equal(first.hasAttribute('aria-busy'), false);
});

test('buttons of one setting wait for each other and each is finished', async (fixture) => {
  const { waiting, answer } = held();
  const { sent, controls: [light, dark] } = setup(fixture,
    '<button name="theme" value="light" data-wl-save="URL">L</button><button name="theme" value="dark" data-wl-save="URL">D</button>', answer);
  light.click();
  dark.click();
  dark.click(); // its value is waiting already
  await tick();
  assert.equal(sent.length, 1);
  waiting[0].resolve();
  await tick(10);
  assert.equal(light.dataset.wlSaveState, 'saved');
  assert.equal(light.hasAttribute('aria-busy'), false);
  assert.deepEqual(sent.map((s) => s.json), [{ theme: 'light' }, { theme: 'dark' }]);
  waiting[1].resolve();
  await tick(10);
  assert.equal(dark.dataset.wlSaveState, 'saved');
});

test('the same name for another record does not wait', async (fixture) => {
  const { answer } = held();
  const { sent, controls: [one, two] } = setup(fixture,
    '<input type="checkbox" name="on" data-wl-save="URL" data-wl-payload="{&quot;id&quot;:1}"><input type="checkbox" name="on" data-wl-save="URL" data-wl-payload="{&quot;id&quot;:2}">', answer);
  one.click();
  two.click();
  await tick();
  assert.equal(sent.length, 2);
});

test('the failure text comes from the configuration, and the control wins', async (fixture) => {
  const config = { texts: { saveFailed: 'Ikke gemt' } };
  const { controls: [first, second], toasts } = setup(fixture,
    '<input type="checkbox" name="a" data-wl-save="URL"><input type="checkbox" name="b" data-wl-save="URL" data-wl-save-failed="Nope">',
    async () => ok({ ok: false }), config);
  first.click();
  second.click();
  await tick(10);
  assert.deepEqual(toasts, ['danger: Ikke gemt', 'danger: Nope']);
});

test('buttons that stand for separate actions are all sent', async (fixture) => {
  const { waiting, answer } = held();
  const { sent, controls: [five, six, seven] } = setup(fixture,
    '<button name="productId" value="5" data-wl-save="URL">5</button><button name="productId" value="6" data-wl-save="URL">6</button><button name="productId" value="7" data-wl-save="URL">7</button>', answer);
  five.click();
  six.click();
  seven.click();
  seven.click(); // a double click
  for (let i = 0; i < 3; i++) {
    await tick(10);
    waiting[i].resolve();
  }
  await tick(10);
  assert.deepEqual(sent.map((s) => s.json.productId), ['5', '6', '7']);
  assert.deepEqual([five, six, seven].map((b) => b.dataset.wlSaveState), ['saved', 'saved', 'saved']);
});

test('choosing the first button again while it is sent is the newest choice', async (fixture) => {
  const { waiting, answer } = held();
  const { sent, controls: [light, dark] } = setup(fixture,
    '<button name="theme" value="light" data-wl-save="URL">L</button><button name="theme" value="dark" data-wl-save="URL">D</button>', answer);
  light.click();
  dark.click();
  light.click();
  for (let i = 0; i < 3; i++) {
    await tick(10);
    waiting[i].resolve();
  }
  await tick(10);
  assert.deepEqual(sent.map((s) => s.json.theme), ['light', 'dark', 'light']);
});

test('a switch whose choice another one replaced shows what was saved', async (fixture) => {
  const { waiting, answer } = held();
  const { sent, said, controls: [first, second] } = setup(fixture,
    '<input type="checkbox" name="on" data-wl-save="URL"><input type="checkbox" name="on" data-wl-save="URL">', answer);
  const done = [];
  fixture.addEventListener('wl:save-success', (e) => done.push([e.target === second ? 'second' : 'first', e.detail.value]));
  first.click();
  second.click(); // waits
  first.click(); // off again: replaces it
  await tick();
  waiting[0].resolve();
  await tick(10);
  waiting[1].resolve();
  await tick(10);
  assert.equal(sent.length, 2);
  assert.equal(second.checked, false);
  assert.equal(second.dataset.wlSaveState, 'saved');
  assert.deepEqual(done, [['second', false], ['first', false]]);
  assert.equal(said.length, 1, 'announced once');
});

test('replaced controls are let go while another one keeps the setting', async (fixture) => {
  const html = '<input type="checkbox" name="on" data-wl-save="/save-test">';
  const { save, control } = setup(fixture, html);
  const add = () => {
    const holder = el('div');
    holder.append(parseHtml(html));
    fixture.append(holder);
    save.bind(holder);
    return holder;
  };
  const old = add();
  let asked = 0;
  Object.defineProperty(old.firstElementChild, 'isConnected', { get: () => { asked++; return false; } });
  old.remove();
  add();
  const before = asked;
  add();
  assert.equal(control.isConnected, true);
  assert.equal(before, 1);
  assert.equal(asked, before, 'no longer held');
});
