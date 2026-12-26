import { Bus } from '../core.js';
import { createSave } from '../save.js';
import { el, parseHtml } from '../dom.js';
import { assert, test, tick } from './testkit.js';

const ok = (data = null) => ({ data, response: { url: location.href, redirected: false } });

/** One module instance per test in its own element; its events do not reach the page's runtime, which listens too. */
function setup(fixture, html, answer = async () => ok()) {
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
  const save = createSave({ http, ui, commands: { run: () => {} }, bus: new Bus(), config: {}, scope });
  save.bind(scope);
  return { sent, toasts, said, ui, save, control: scope.querySelector('[data-wl-save]') };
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
