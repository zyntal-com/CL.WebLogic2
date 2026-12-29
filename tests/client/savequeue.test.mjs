import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createSaveQueue } from '../../src/CL.WebLogic/Client/src/savequeue.js';

function setup(confirmed) {
  const log = [];
  const calls = [];
  const queue = createSaveQueue({
    confirmed,
    send: (value) => new Promise((resolve, reject) => calls.push({ value, resolve, reject })),
    apply: (value, { sent }) => log.push(`apply ${value} for ${sent}`),
    state: (name, detail) => log.push(`${name} ${detail.value}`)
  });
  return { queue, calls, log };
}
const tick = () => new Promise((resolve) => setImmediate(resolve));

test('a saved value is confirmed', async () => {
  const { queue, calls, log } = setup(false);
  const done = queue.save(true);
  assert.equal(queue.busy, true);
  calls[0].resolve();
  assert.equal(await done, true);
  assert.equal(queue.confirmed, true);
  assert.equal(queue.busy, false);
  assert.deepEqual(log, ['saving true', 'saved true']);
});

test('one request at a time, and only the newest waiting value is sent', async () => {
  const { queue, calls, log } = setup(0);
  const done = queue.save(1);
  queue.save(2);
  queue.save(3);
  queue.save(4);
  assert.equal(calls.length, 1);
  calls[0].resolve();
  await tick();
  assert.deepEqual(calls.map((c) => c.value), [1, 4]);
  calls[1].resolve();
  assert.equal(await done, true);
  assert.equal(queue.confirmed, 4);
  assert.deepEqual(log, ['saving 1', 'saving 4', 'saved 4']);
});

test('going back to what was just saved sends nothing more', async () => {
  const { queue, calls } = setup(false);
  const done = queue.save(true);
  queue.save(false);
  queue.save(true);
  calls[0].resolve();
  assert.equal(await done, true);
  assert.equal(calls.length, 1);
});

test('a failure goes back to the confirmed value', async () => {
  const { queue, calls, log } = setup('a');
  const done = queue.save('b');
  calls[0].reject(new Error('no'));
  assert.equal(await done, false);
  assert.equal(queue.confirmed, 'a');
  assert.deepEqual(log, ['saving b', 'apply a for b', 'failed b']);
});

test('a failure with a newer value waiting sends that one instead of going back', async () => {
  const { queue, calls, log } = setup(1);
  const done = queue.save(2);
  queue.save(3);
  calls[0].reject(new Error('no'));
  await tick();
  calls[1].resolve();
  assert.equal(await done, true);
  assert.deepEqual(log, ['saving 2', 'saving 3', 'saved 3']);
});

test('after a failure the original value is sent again when it is waiting: the server may have saved the failed one', async () => {
  const { queue, calls } = setup(false);
  const done = queue.save(true);
  queue.save(false);
  calls[0].reject(new Error('timeout'));
  await tick();
  assert.deepEqual(calls.map((c) => c.value), [true, false]);
  calls[1].resolve();
  assert.equal(await done, true);
});

test('a save started when the last one ended is a new save', async () => {
  // Audit: it counted as waiting for a save that had already looked for waiting values, and was dropped.
  for (const [settle, ended] of [['resolve', 'saved'], ['reject', 'failed']]) {
    const calls = [];
    let nested = null;
    const queue = createSaveQueue({
      confirmed: 0,
      send: (value) => new Promise((resolve, reject) => calls.push({ value, resolve, reject })),
      apply: () => {},
      state: (name, { value }) => {
        if (name === ended && value === 1) nested = queue.save(2);
      }
    });
    const first = queue.save(1);
    calls[0][settle](settle === 'reject' ? new Error('no') : undefined);
    assert.equal(await first, settle === 'resolve');
    assert.deepEqual(calls.map((c) => c.value), [1, 2]);
    assert.equal(queue.busy, true);
    calls[1].resolve();
    assert.equal(await nested, true);
    assert.equal(queue.confirmed, 2);
    assert.equal(queue.busy, false);
  }
});

test('latest is what the control should show', async () => {
  const { queue, calls } = setup(1);
  assert.equal(queue.latest, 1);
  const done = queue.save(2);
  assert.equal(queue.latest, 2);
  queue.save(3);
  assert.equal(queue.latest, 3);
  assert.equal(queue.confirmed, 1);
  calls[0].resolve();
  await tick();
  calls[1].reject(new Error('no'));
  await done;
  assert.equal(queue.latest, 2);
});

test('the server may answer with the value it kept', async () => {
  const { queue, calls, log } = setup(0);
  const done = queue.save(150);
  calls[0].resolve({ value: 100 });
  assert.equal(await done, true);
  assert.equal(queue.confirmed, 100);
  assert.deepEqual(log, ['saving 150', 'apply 100 for 150', 'saved 150']);
});

test('controls of one setting take turns, and each hears how its own save went', async () => {
  const calls = [];
  const log = [];
  const queue = createSaveQueue({
    confirmed: 'a',
    send: (value, from) => new Promise((resolve, reject) => calls.push({ value, from, resolve, reject })),
    apply: (value, { from }) => log.push(`${from}: apply ${value}`),
    state: (name, { value, from }) => log.push(`${from}: ${name} ${value}`)
  });
  const done = queue.save('b', 'first');
  queue.save('c', 'second');
  assert.equal(calls.length, 1);
  assert.equal(queue.newest('first'), false);
  assert.equal(queue.newest('second'), true);
  calls[0].reject(new Error('no'));
  await tick();
  assert.deepEqual(calls.map((c) => `${c.from} ${c.value}`), ['first b', 'second c']);
  calls[1].resolve();
  assert.equal(await done, true);
  assert.deepEqual(log, ['first: saving b', 'first: apply a', 'first: failed b', 'second: saving c', 'second: saved c']);
  assert.equal(queue.newest('second'), false);
});

/** A queue used by more than one control; the log names the control. */
function shared(confirmed) {
  const calls = [];
  const log = [];
  const queue = createSaveQueue({
    confirmed,
    send: (value, from) => new Promise((resolve, reject) => calls.push({ value, from, resolve, reject })),
    apply: (value, { sent, from }) => log.push(`${from}: apply ${value} for ${sent}`),
    state: (name, { value, from, superseded }) => log.push(`${from}: ${name} ${value}${superseded ? ' superseded' : ''}`)
  });
  return { queue, calls, log };
}

/** Answers every request in turn until the queue is idle. */
async function drain(queue, calls, from = 0) {
  for (let i = from; queue.busy; i++) {
    calls[i].resolve();
    await tick();
  }
}

test('actions of their own are all sent, in order', async () => {
  const { queue, calls } = shared(5);
  const done = queue.save(5, 'a', { own: true });
  queue.save(6, 'b', { own: true });
  queue.save(5, 'c', { own: true }); // the same value as the confirmed one is still an action
  queue.save(7, 'd', { own: true });
  await drain(queue, calls);
  assert.equal(await done, true);
  assert.deepEqual(calls.map((c) => `${c.from} ${c.value}`), ['a 5', 'b 6', 'c 5', 'd 7']);
});

test('an action asked for again while it waits moves to the end and is sent once', async () => {
  const { queue, calls } = shared('');
  queue.save('a', 'a', { own: true });
  queue.save('b', 'b', { own: true });
  queue.save('c', 'c', { own: true });
  queue.save('b', 'b', { own: true });
  assert.equal(queue.latest, 'b');
  await drain(queue, calls);
  assert.deepEqual(calls.map((c) => c.value), ['a', 'c', 'b']);
});

test('a control whose waiting value was replaced is finished with what the server has', async () => {
  const { queue, calls, log } = shared(false);
  const done = queue.save(true, 'a');
  queue.save(true, 'b');
  queue.save(false, 'c');
  await drain(queue, calls);
  assert.equal(await done, true);
  assert.deepEqual(calls.map((c) => `${c.from} ${c.value}`), ['a true', 'c false']);
  assert.deepEqual(log, ['a: saving true', 'a: saved true', 'c: saving false', 'b: apply false for true', 'b: saved false superseded', 'c: saved false']);
});

test('a control whose value was not needed any more is finished too', async () => {
  const { queue, calls, log } = shared(false);
  queue.save(true, 'a');
  queue.save(false, 'b');
  queue.save(true, 'c');
  await drain(queue, calls);
  assert.equal(calls.length, 1);
  // c's value was never sent: the server had it already.
  assert.deepEqual(log, ['a: saving true', 'b: apply true for false', 'b: saved true superseded', 'c: saved true superseded', 'a: saved true']);
});

test('the sender whose own newer value was replaced goes back as well', async () => {
  const { queue, calls, log } = shared(false);
  queue.save(true, 'a');
  queue.save(false, 'a');
  queue.save(true, 'b');
  await drain(queue, calls);
  assert.equal(calls.length, 1);
  assert.deepEqual(log, ['a: saving true', 'b: saved true superseded', 'a: apply true for false', 'a: saved true']);
});

test('a superseded control fails with the save that replaced it', async () => {
  const { queue, calls, log } = shared('x');
  const done = queue.save('a', 'a');
  queue.save('b', 'b');
  queue.save('c', 'c');
  calls[0].resolve();
  await tick();
  calls[1].reject(new Error('no'));
  assert.equal(await done, false);
  assert.deepEqual(log.slice(-4), ['b: apply a for b', 'b: failed b superseded', 'c: apply a for c', 'c: failed c']);
});

test('a newer reading of the server is adopted only between saves', async () => {
  const { queue, calls } = setup(1);
  queue.adopt(2);
  assert.equal(queue.confirmed, 2);
  const done = queue.save(3);
  queue.adopt(9);
  assert.equal(queue.confirmed, 2);
  calls[0].resolve();
  await done;
});
