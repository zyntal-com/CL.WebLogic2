import { createWidgets } from '../widgets.js';
import { Bus } from '../core.js';
import { swap } from '../dom.js';
import { assert, test, setHtml } from './testkit.js';

function setup(fixture, html, request) {
  setHtml(fixture, html);
  const requests = [];
  const toasts = [];
  const bus = new Bus();
  const errors = [];
  bus.on('refresh:error', (detail) => errors.push(detail));
  const http = {
    request: (url, options) => {
      requests.push({ url, options });
      return request(url, options);
    }
  };
  const widgets = createWidgets({ http, commands: { run: () => {} }, ui: { toast: (message) => toasts.push(message) }, bus, swap, enhance: () => {}, unmount: () => {} });
  return { widgets, requests, toasts, errors };
}

const fragment = (html) => async () => ({ data: html, headers: new Headers({ 'X-WebLogic-Fragment': '1' }), response: { url: location.href } });

test('two widgets refreshing from the same URL do not cancel each other', async (fixture) => {
  // Audit M11: both used the key 'refresh:' + url, so the second refresh aborted the first.
  const { widgets, requests } = setup(fixture, '<div id="a" data-wl-refresh="/_weblogic/widgets/clock"></div><div id="b" data-wl-refresh="/_weblogic/widgets/clock"></div>', fragment('<p>now</p>'));
  const a = fixture.querySelector('#a');
  const b = fixture.querySelector('#b');
  assert.equal(await widgets.refresh(a), true);
  assert.equal(await widgets.refresh(b), true);
  assert.equal(await widgets.refresh(a), true);
  assert.equal(requests.length, 3);
  assert.ok(requests[0].options.key !== requests[1].options.key, 'keys differ per element');
  assert.equal(requests[0].options.key, requests[2].options.key, 'the same element keeps its key');
  assert.equal(b.textContent, 'now');
  assert.ok(!requests[0].options.background, 'a refresh the app asks for is not a background request');
});

test('action rows sharing a URL get their own keys', async (fixture) => {
  const { widgets, requests } = setup(fixture, '<button id="one" data-wl-action="/rows/do" data-wl-payload="{&quot;id&quot;:1}">1</button>'
    + '<button id="two" data-wl-action="/rows/do" data-wl-payload="{&quot;id&quot;:2}">2</button>', async () => ({ data: {}, headers: new Headers(), response: { url: location.href } }));
  await widgets.action(fixture.querySelector('#one'));
  await widgets.action(fixture.querySelector('#two'));
  assert.ok(requests[0].options.key !== requests[1].options.key);
});

test('cancelled actions and refreshes are silent', async (fixture) => {
  const { widgets, toasts, errors } = setup(fixture, '<button id="go" data-wl-action="/rows/do">go</button><div id="r" data-wl-refresh="/x"></div>', async () => {
    throw new DOMException('replaced', 'AbortError');
  });
  assert.equal(await widgets.action(fixture.querySelector('#go')), null);
  assert.equal(await widgets.refresh(fixture.querySelector('#r')), false);
  assert.equal(toasts.length, 0);
  assert.equal(errors.length, 0);
});

test('an action still runs, into the same widget, when a refresh replaced its button while it was asking', async (fixture) => {
  setHtml(fixture, '<div data-wl-widget="w"><button data-wl-action="/x" data-wl-confirm="Sure?">x</button></div>');
  const widget = fixture.querySelector('[data-wl-widget]');
  const sent = [];
  let answer;
  const widgets = createWidgets({
    http: { request: async (url) => { sent.push(url); return fragment('<p>done</p>')(); } },
    commands: { run: () => {} }, ui: { toast: () => {}, confirm: () => new Promise((resolve) => { answer = resolve; }) }, bus: new Bus(), swap, enhance: () => {}, unmount: () => {}
  });
  const button = widget.querySelector('button');
  const done = widgets.action(button);
  assert.equal(await widgets.action(button), null); // already asking
  widget.replaceChildren('refreshed');
  answer(true);
  await done;
  assert.deepEqual(sent, ['/x']);
  assert.equal(widget.textContent, 'done');
});
