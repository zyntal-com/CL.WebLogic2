import { createForms, readFormValues } from '../forms.js';
import { Bus } from '../core.js';
import { createUi } from '../ui.js';
import { assert, test, setHtml } from './testkit.js';

function setup(fixture, html, responder) {
  setHtml(fixture, html);
  const requests = [];
  const navigated = [];
  const http = {
    csrfToken: async () => 'token',
    request: async (url, options) => {
      requests.push({ url, options });
      return { data: responder(url, options) };
    }
  };
  const forms = createForms({ http, ui: createUi(), commands: { run: () => {} }, bus: new Bus(), navigate: (u) => navigated.push(u), config: { csrfField: '__wl_csrf', csrfHeader: 'X-CSRF-Token' } });
  const form = fixture.querySelector('form');
  forms.bind(fixture);
  return { forms, form, requests, navigated };
}

const schema = (fields) => `<script type="application/json" data-wl-form-schema>${JSON.stringify({ fields })}</script>`;

test('client validation blocks submit and shows errors', async (fixture) => {
  const { forms, form, requests } = setup(fixture,
    `<form data-wl-form action="/save" method="post">${schema([{ name: 'email', label: 'E-mail', type: 'email', required: true }])}<input name="email"></form>`,
    () => ({ ok: true }));
  assert.equal(await forms.submit(form), null);
  assert.equal(requests.length, 0);
  assert.equal(form.querySelector('.wl-field-error').textContent, 'E-mail is required.');
});

test('server errors are shown; success redirects locally only', async (fixture) => {
  let reply = { ok: false, errors: { name: ['Taken'] }, summary: 'Please fix' };
  const { forms, form, navigated } = setup(fixture, '<form data-wl-form action="/save"><input name="name" value="x"></form>', () => reply);
  await forms.submit(form);
  assert.equal(form.querySelector('.wl-field-error').textContent, 'Taken');
  reply = { ok: true, redirect: 'https://evil.test/' };
  await forms.submit(form);
  assert.equal(navigated.length, 0);
  reply = { ok: true, redirect: '/done' };
  await forms.submit(form);
  assert.deepEqual(navigated, ['/done']);
  assert.equal(form.querySelectorAll('[data-wl-error]').length, 0);
});

test('commands only run when this site answered the form', async (fixture) => {
  // Security review: a cross-origin form response could run commands (and swap HTML in).
  setHtml(fixture, '<form data-wl-form action="/save"><input name="name" value="x"></form>');
  const ran = [];
  let answeredBy = globalThis.location.origin + '/save';
  const http = {
    csrfToken: async () => 'token',
    request: async () => ({ data: { ok: true, commands: [{ type: 'toast', message: 'hi' }] }, response: { url: answeredBy } })
  };
  const forms = createForms({ http, ui: createUi(), commands: { run: (c) => ran.push(...c) }, bus: new Bus(), navigate: () => {}, config: { csrfField: '__wl_csrf', csrfHeader: 'X-CSRF-Token' } });
  const form = fixture.querySelector('form');
  forms.bind(fixture);
  await forms.submit(form);
  assert.equal(ran.length, 1);
  answeredBy = 'https://evil.test/save';
  await forms.submit(form);
  assert.equal(ran.length, 1);
});

test('double submit is ignored while busy', async (fixture) => {
  let release;
  const { forms, form, requests } = setup(fixture, '<form data-wl-form action="/slow"><button>Go</button></form>', () => ({ ok: true }));
  const slow = new Promise((resolve) => (release = resolve));
  const original = forms.submit;
  const first = original(form);
  const second = original(form);
  release();
  await slow;
  await first;
  assert.equal(await second, null);
  assert.equal(requests.length, 1);
});

test('form fields named like object internals stay plain fields', (fixture) => {
  // Security audit LOW-13: values[name] = … with name "__proto__" replaced the object's prototype.
  setHtml(fixture, '<form><input name="__proto__" value="a"><input name="__proto__" value="b"><input name="constructor" value="c"></form>');
  const values = readFormValues(fixture.querySelector('form'));
  assert.equal(Object.getPrototypeOf(values), Object.prototype);
  assert.equal(JSON.stringify(values), '{"__proto__":["a","b"],"constructor":"c"}');
});

function capture(fixture, html, request) {
  setHtml(fixture, html);
  const toasts = [];
  const unmounted = [];
  const http = { csrfToken: async () => 'token', request };
  const ui = { ...createUi(), toast: (message) => toasts.push(message) };
  const forms = createForms({ http, ui, commands: { run: () => {} }, bus: new Bus(), navigate: () => {}, unmount: (root) => unmounted.push(root),
    config: { csrfField: '__wl_csrf', csrfHeader: 'X-CSRF-Token' } });
  forms.bind(fixture);
  return { forms, form: fixture.querySelector('form'), toasts, unmounted };
}

test('the CSRF form field is never sent to another site', async (fixture) => {
  // Audit L37 (MED-22 part 2): new FormData(form) carried the hidden __wl_csrf field cross-origin.
  const sent = [];
  const { forms, form } = capture(fixture, '<form data-wl-form action="https://other.example/save" method="post"><input type="hidden" name="__wl_csrf" value="secret"><input name="name" value="x">'
    + '<button formaction="/save">Here</button></form>', async (url, options) => {
    sent.push({ url, form: options.form });
    return { data: { ok: true } };
  });
  await forms.submit(form);
  assert.equal(sent[0].form.has('__wl_csrf'), false);
  assert.equal(sent[0].form.get('name'), 'x');
  await forms.submit(form, form.querySelector('button'));
  assert.equal(sent[1].form.get('__wl_csrf'), 'secret');
});

test('GET forms send their values in the query string and no body', async (fixture) => {
  // Audit L35: fetch refuses a GET with a body, so method="get" forms always failed.
  const sent = [];
  const { forms, form } = capture(fixture, '<form data-wl-form action="/search" method="get"><input type="hidden" name="__wl_csrf" value="secret"><input name="q" value="a b"></form>',
    async (url, options) => {
      sent.push({ url, options });
      return { data: { ok: true } };
    });
  await forms.submit(form);
  assert.equal(sent[0].options.method, 'GET');
  assert.equal(sent[0].options.form, undefined);
  assert.equal(new URL(sent[0].url).pathname + new URL(sent[0].url).search, '/search?q=a+b');
});

test('a cancelled submit is not reported', async (fixture) => {
  const { forms, form, toasts } = capture(fixture, '<form data-wl-form action="/save"><input name="name" value="x"></form>', async () => {
    throw new DOMException('replaced', 'AbortError');
  });
  assert.equal(await forms.submit(form), null);
  assert.equal(toasts.length, 0);
});

test('removing a repeater item unmounts its modules first', (fixture) => {
  // Audit info: the removed item's modules were never cleaned up.
  const { form, unmounted } = capture(fixture, `<form data-wl-form="f"><fieldset data-wl-repeater="Lines" data-wl-repeater-min="0">
    <div data-wl-repeater-items><div data-wl-repeater-item id="item0"><input name="Lines[0].P"><button type="button" data-wl-repeater-remove>Remove</button></div></div>
    </fieldset></form>`, async () => ({ data: {} }));
  const item = form.querySelector('#item0');
  form.querySelector('[data-wl-repeater-remove]').click();
  assert.equal(unmounted.length, 1);
  assert.equal(unmounted[0], item);
  assert.equal(form.querySelector('#item0'), null);
});
