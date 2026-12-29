import { test } from 'node:test';
import assert from 'node:assert/strict';
import { Bus } from '../../src/CL.WebLogic/Client/src/core.js';
import { createHttp } from '../../src/CL.WebLogic/Client/src/http.js';
import { createReauthentication, returnAddress } from '../../src/CL.WebLogic/Client/src/reauth.js';

const challenge = 'WebLogic error="reauthentication_required"';
const config = { basePath: '/app', csrfHeader: 'X-CSRF-Token', csrfUrl: '/_weblogic/csrf', reauthRedirect: true };

function setup(overrides = {}) {
  const bus = new Bus();
  const events = [];
  const visited = [];
  bus.on('auth:reauthenticate', (detail) => events.push(detail));
  const location = () => ({ pathname: '/app/orders', search: '?page=2', hash: '#list' });
  const refused = createReauthentication({ bus, config: { ...config, ...overrides }, navigate: (url) => visited.push(url), location });
  const refuse = (headers, extra = {}) => refused({ status: 401, header: (name) => headers[name] ?? null, url: '/app/api/x', ...extra });
  return { bus, events, visited, refuse };
}

test('the return address is this page without the base path', () => {
  assert.equal(returnAddress({ pathname: '/app/a', search: '?b=1', hash: '' }, '/app'), '/a?b=1');
  assert.equal(returnAddress({ pathname: '/application', search: '', hash: '' }, '/app'), '/application');
  assert.equal(returnAddress({ pathname: '//evil.test', search: '', hash: '' }), '/');
});

test('an old sign-in publishes one event and, when the site asks for it, goes to the login page and back', () => {
  const { events, visited, refuse } = setup();
  refuse({ 'WWW-Authenticate': challenge, 'X-WebLogic-Reauthenticate': '/app/login?reauth=1' });
  assert.equal(events.length, 1);
  assert.deepEqual(visited, ['/app/login?reauth=1&returnUrl=%2Forders%3Fpage%3D2%23list']);
});

test('it stays on the page without the setting, for background requests, when a handler says so and for other 401s', () => {
  const headers = { 'WWW-Authenticate': challenge, 'X-WebLogic-Reauthenticate': '/app/login?reauth=1' };
  const off = setup({ reauthRedirect: false });
  off.refuse(headers);
  assert.equal(off.events.length, 1);
  assert.deepEqual(off.visited, []);

  const background = setup();
  background.refuse(headers, { background: true });
  assert.equal(background.events.length, 1);
  assert.deepEqual(background.visited, []);

  const handled = setup();
  handled.bus.on('auth:reauthenticate', (_, event) => event.preventDefault());
  handled.refuse(headers);
  assert.deepEqual(handled.visited, []);

  const other = setup();
  other.refuse({ 'WWW-Authenticate': 'WebLogic' });
  other.refuse({ 'WWW-Authenticate': 'Bearer error="reauthentication_required"' });
  assert.equal(other.events.length, 0);
});

test('a header naming another site is never followed', () => {
  for (const path of ['https://evil.test/login', '//evil.test', '/\\evil.test', 'javascript:alert(1)']) {
    const { events, visited, refuse } = setup();
    refuse({ 'WWW-Authenticate': challenge, 'X-WebLogic-Reauthenticate': path });
    assert.equal(events[0].confirmUrl, null);
    assert.deepEqual(visited, []);
  }
});

test('http reports refused requests of this site only', async () => {
  const refused = [];
  const answer = (url) => Promise.resolve(Object.defineProperty(new Response('', { status: 401, headers: { 'WWW-Authenticate': challenge } }), 'url', { value: url }));
  let answeredBy = 'https://site.test/api';
  const http = createHttp({ config, origin: 'https://site.test', fetchImpl: () => answer(answeredBy), onRefused: (r) => refused.push(r) });
  await assert.rejects(http.request('/api', { background: true }));
  assert.equal(refused.length, 1);
  assert.equal(refused[0].background, true);
  assert.equal(refused[0].header('WWW-Authenticate'), challenge);
  answeredBy = 'https://other.test/api';
  await assert.rejects(http.request('/api'));
  await assert.rejects(http.request('https://other.test/api'));
  assert.equal(refused.length, 1);
});
