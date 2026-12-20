import { test } from 'node:test';
import assert from 'node:assert/strict';
import { normalizeCommand, COMMANDS } from '../../src/CL.WebLogic/Client/src/commands.js';
import { backoffDelay, createRealtime, parseEnvelope, toWebSocketUrl } from '../../src/CL.WebLogic/Client/src/realtime.js';

test('commands are allowlisted and validated', () => {
  assert.deepEqual(COMMANDS, ['toast', 'overlay', 'redirect', 'navigate', 'reload', 'replace', 'remove', 'addClass', 'removeClass']);
  assert.equal(normalizeCommand({ type: 'eval', code: 'x' }), null);
  assert.equal(normalizeCommand({ type: 'redirect', url: 'https://evil.test' }), null);
  assert.equal(normalizeCommand({ type: 'navigate', url: '//evil.test' }), null);
  assert.deepEqual(normalizeCommand({ type: 'redirect', url: '/ok' }), { type: 'redirect', url: '/ok' });
  assert.equal(normalizeCommand({ type: 'addClass', selector: 'p', className: 'a" onclick="x' }), null);
  assert.deepEqual(normalizeCommand({ type: 'toast', message: 'hi', variant: 'weird' }), { type: 'toast', message: 'hi', variant: 'info' });
  assert.equal(normalizeCommand({ type: 'overlay', title: 't', message: 'm', duration: 1e9 }).duration, 60000);
  assert.equal(normalizeCommand(null), null);
  assert.equal(normalizeCommand('toast'), null);
});

test('backoff grows exponentially, is capped and jittered', () => {
  const mid = () => 0.5;
  assert.equal(backoffDelay(0, { random: mid }), 1000);
  assert.equal(backoffDelay(3, { random: mid }), 8000);
  assert.equal(backoffDelay(20, { random: mid }), 30000);
  assert.equal(backoffDelay(0, { random: () => 0 }), 750);
  assert.equal(backoffDelay(0, { random: () => 1 }), 1250);
});

test('realtime connects to this site only and server messages cannot pose as client events', () => {
  // Security audit LOW-13.
  const events = [];
  const sources = [];
  globalThis.EventSource = class {
    constructor(url) { this.url = url; this.listeners = {}; sources.push(this); }
    addEventListener(type, handler) { this.listeners[type] = handler; }
    removeEventListener(type) { delete this.listeners[type]; }
    close() {}
  };
  try {
    const realtime = createRealtime({ bus: { emit: (type, detail) => events.push([type, detail]) }, config: {}, location: { href: 'https://site.test/page' } });
    assert.throws(() => realtime.connect({ url: '//evil.test/sse' }));
    assert.throws(() => realtime.connect({ url: 'https://evil.test/sse' }));
    assert.equal(sources.length, 0);

    realtime.connect({ url: '/sse' });
    assert.equal(sources.length, 1);
    assert.equal(sources[0].url, 'https://site.test/sse');
    sources[0].listeners.message({ data: '{"type":"status","data":{"status":"open"}}', lastEventId: '' });
    sources[0].listeners.message({ data: '{"type":"order.paid","data":1}', lastEventId: '' });
    const names = events.map((e) => e[0]);
    // realtime:status events come from the client only (they carry no envelope type).
    assert.ok(events.filter((e) => e[0] === 'realtime:status').every((e) => !('type' in e[1])));
    assert.ok(names.includes('realtime:order.paid'));
    realtime.disconnect();
  } finally {
    delete globalThis.EventSource;
  }
});

test('envelopes are validated', () => {
  assert.deepEqual(parseEnvelope('{"id":7,"type":"post.created","channel":"posts","data":{"id":1}}'),
    { id: '7', type: 'post.created', channel: 'posts', data: { id: 1 }, timestamp: null });
  assert.equal(parseEnvelope('{"type":"<script>"}'), null);
  assert.equal(parseEnvelope('{"data":1}'), null);
  assert.equal(parseEnvelope('nope'), null);
  assert.equal(toWebSocketUrl('/_weblogic/realtime/ws', 'https://site.test/page'), 'wss://site.test/_weblogic/realtime/ws');
  assert.equal(toWebSocketUrl('/ws', 'http://localhost:5000/'), 'ws://localhost:5000/ws');
});
