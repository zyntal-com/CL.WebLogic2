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
