import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createRealtime } from '../../src/CL.WebLogic/Client/src/realtime.js';

/**
 * A connection stand-in. fire() calls every handler ever added (like a browser event that was
 * already queued when the listener went away), so the handlers' own "still current?" check is tested;
 * `listening` counts what removeEventListener left.
 */
class FakeConnection {
  static created = [];
  constructor(url) {
    this.url = url;
    this.readyState = 1;
    this.handlers = [];
    this.active = new Set();
    this.closed = false;
    this.sent = [];
    FakeConnection.created.push(this);
  }
  addEventListener(type, handler) {
    this.handlers.push([type, handler]);
    this.active.add(handler);
  }
  removeEventListener(type, handler) {
    this.active.delete(handler);
  }
  get listening() {
    return this.active.size;
  }
  fire(type, event = {}) {
    for (const [t, handler] of this.handlers) if (t === type) handler(event);
  }
  close() {
    this.closed = true;
  }
  send(message) {
    this.sent.push(message);
  }
}

function setup(transport) {
  FakeConnection.created = [];
  const globals = {};
  globalThis.EventSource = FakeConnection;
  globalThis.WebSocket = FakeConnection;
  globalThis.addEventListener = (type, handler) => (globals[type] = handler);
  const statuses = [];
  const realtime = createRealtime({
    bus: { emit: (type, detail) => type === 'realtime:status' && statuses.push(detail.status) },
    config: { realtime: { transport } },
    location: { href: 'https://site.test/page' }
  });
  const cleanup = () => {
    realtime.disconnect();
    delete globalThis.EventSource;
    delete globalThis.WebSocket;
    delete globalThis.addEventListener;
  };
  return { realtime, statuses, online: () => globals.online(), created: FakeConnection.created, cleanup };
}

test('a socket closed by disconnect() cannot disturb the next connection', () => {
  // Audit M10: the old socket's late close set socket = null and scheduled a retry (two live sockets).
  const { realtime, created, cleanup } = setup('ws');
  try {
    realtime.connect();
    const [first] = created;
    first.fire('open');
    realtime.disconnect();
    assert.equal(first.listening, 0, 'disconnect removes the listeners before closing');
    realtime.connect();
    const second = created[1];
    second.fire('open');
    assert.equal(realtime.status, 'open');

    first.fire('close'); // arrives late
    assert.equal(realtime.status, 'open');
    assert.equal(realtime.send({ hello: 1 }), true);
    assert.deepEqual(second.sent, ['{"hello":1}']);
    assert.equal(created.length, 2, 'no reconnect was started');
  } finally {
    cleanup();
  }
});

test('a replaced EventSource cannot close the current one', () => {
  const { realtime, created, cleanup } = setup('sse');
  try {
    realtime.connect();
    realtime.connect();
    const [first, second] = created;
    assert.equal(first.closed, true);
    first.fire('error');
    first.fire('message', { data: '{"type":"stale"}', lastEventId: '9' });
    assert.equal(second.closed, false);
    assert.equal(realtime.lastEventId, null);
    second.fire('open');
    assert.equal(realtime.status, 'open');
  } finally {
    cleanup();
  }
});

test('going online reconnects only while waiting for the retry timer', () => {
  const { realtime, created, online, cleanup } = setup('sse');
  try {
    realtime.connect();
    created[0].fire('error');
    assert.equal(realtime.status, 'reconnecting');
    online(); // waiting for the timer: connect now
    assert.equal(created.length, 2);
    online(); // the attempt is still connecting: nothing to do
    online();
    assert.equal(created.length, 2);
    created[1].fire('open');
    online();
    assert.equal(created.length, 2);
  } finally {
    cleanup();
  }
});
