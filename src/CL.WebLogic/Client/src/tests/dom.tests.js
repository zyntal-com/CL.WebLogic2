import { el, parseHtml, swap, setBusy, isSafeUrlValue } from '../dom.js';
import { assert, test, setHtml } from './testkit.js';

test('el creates text, never markup', () => {
  const node = el('p', { class: ['a', 'b'] }, '<img src=x onerror=alert(1)>');
  assert.equal(node.children.length, 0);
  assert.equal(node.textContent, '<img src=x onerror=alert(1)>');
  assert.equal(node.className, 'a b');
});

test('el refuses event handler attributes', () => {
  assert.throws(() => el('a', { onclick: 'x()' }));
});

test('el refuses srcdoc (audit L38)', () => {
  assert.throws(() => el('iframe', { srcdoc: '<script>parent.__wlPwned = 1</script>' }));
  assert.throws(() => el('iframe', { SRCDOC: '<p>x</p>' }));
});

test('el drops javascript: and data: URLs', () => {
  assert.equal(el('a', { href: ' JaVa\tScript:alert(1)' }).hasAttribute('href'), false);
  assert.equal(el('img', { src: 'data:text/html,x' }).hasAttribute('src'), false);
  assert.equal(el('a', { href: '/ok' }).getAttribute('href'), '/ok');
  assert.ok(isSafeUrlValue('https://example.test'));
});

test('parseHtml removes executable scripts but keeps JSON data', () => {
  const fragment = parseHtml('<div>x</div><script>window.__pwned=1</script><script type="module">x</script><script type="application/json" id="d">{"a":1}</script>');
  assert.equal(fragment.querySelectorAll('script').length, 1);
  assert.equal(fragment.querySelector('script').type, 'application/json');
});

test('parseHtml removes event handlers and script URLs', () => {
  const fragment = parseHtml('<img src="/a.png" onerror="window.__pwned=1"><a href=" javascript:alert(1)" onclick="x()">a</a><form action="vbscript:x"><button formaction="/ok">b</button></form>');
  assert.equal(fragment.querySelector('img').hasAttribute('onerror'), false);
  assert.equal(fragment.querySelector('img').getAttribute('src'), '/a.png');
  assert.equal(fragment.querySelector('a').hasAttribute('href'), false);
  assert.equal(fragment.querySelector('a').hasAttribute('onclick'), false);
  assert.equal(fragment.querySelector('form').hasAttribute('action'), false);
  assert.equal(fragment.querySelector('button').getAttribute('formaction'), '/ok');
});

test('parseHtml defuses nested templates and drops elements that act without script', () => {
  // Security audit HIGH-15: selectors never reach inside <template>.content, which repeaters clone into the page.
  const fragment = parseHtml('<template id="t"><template><img src="/x.png" onerror="window.__pwned=1"><script>window.__pwned=1</script><a href="javascript:x">a</a></template></template>'
    + '<base href="https://evil.test/"><meta http-equiv="refresh" content="0;url=https://evil.test"><object data="javascript:x"></object><embed src="/x">'
    + '<iframe srcdoc="&lt;script&gt;parent.__pwned=1&lt;/script&gt;"></iframe>'
    + '<svg><a href="/ok"><animate attributeName="href" to="javascript:alert(1)"/><animate attributeName="opacity" to="0"/><text>x</text></a></svg>');
  const inner = fragment.querySelector('#t').content.querySelector('template').content;
  assert.equal(inner.querySelector('img').hasAttribute('onerror'), false);
  assert.equal(inner.querySelectorAll('script').length, 0);
  assert.equal(inner.querySelector('a').hasAttribute('href'), false);
  assert.equal(fragment.querySelectorAll('base, meta, object, embed').length, 0);
  assert.equal(fragment.querySelector('iframe').hasAttribute('srcdoc'), false);
  assert.equal(fragment.querySelectorAll('animate').length, 1); // only the link animation goes
});

test('the page enforces Trusted Types and parseHtml uses the weblogic policy', () => {
  if (!globalThis.trustedTypes) return; // browsers without Trusted Types
  let refused = false;
  try {
    document.createElement('div').innerHTML = '<b>raw</b>';
  } catch {
    refused = true;
  }
  assert.ok(refused, 'a raw string reached innerHTML: the CSP should require Trusted Types');
  assert.equal(parseHtml('<b>ok</b>').querySelector('b').textContent, 'ok');
});

test('swap inserts and returns the new elements', (fixture) => {
  setHtml(fixture, '<div id="t">old</div>');
  const inserted = swap(fixture.querySelector('#t'), '<span>a</span><span>b</span>', 'inner');
  assert.equal(inserted.length, 2);
  assert.equal(fixture.querySelector('#t').textContent, 'ab');
  swap(fixture.querySelector('#t'), '<p id="n">new</p>', 'outer');
  assert.ok(fixture.querySelector('#n') && !fixture.querySelector('#t'));
});

test('setBusy disables submit buttons and restores them', (fixture) => {
  setHtml(fixture, '<form><button>Go</button><button type="button">Other</button><input type="submit" disabled></form>');
  const form = fixture.querySelector('form');
  setBusy(form, true);
  assert.ok(form.querySelector('button').disabled);
  assert.equal(form.querySelector('button[type=button]').disabled, false);
  setBusy(form, false);
  assert.equal(form.querySelector('button').disabled, false);
  assert.ok(form.querySelector('input').disabled, 'a button disabled before stays disabled');
});
