import { test } from 'node:test';
import assert from 'node:assert/strict';
import { adoptNonce, pageUrl, policyNonce, sameLayout, scriptUrls, stylesheetUrls } from '../../src/CL.WebLogic/Client/src/navigation.js';

// The smallest element stand-in sameLayout needs.
const shell = (layout) => ({ getAttribute: (name) => (name === 'data-wl-layout' ? layout ?? null : null) });

test('sameLayout compares the data-wl-layout attributes when the theme sets them', () => {
  assert.equal(sameLayout(shell('site'), shell('site'), { layout: '/a.html' }, { layout: '/b.html' }), true);
  assert.equal(sameLayout(shell('site'), shell('auth'), { layout: '/a.html' }, { layout: '/a.html' }), false);
});

test('sameLayout falls back to the layout the server wrote into wl-config', () => {
  assert.equal(sameLayout(shell(), shell(), { layout: '/layouts/site.html' }, { layout: '/layouts/site.html' }), true);
  assert.equal(sameLayout(shell(), shell(), { layout: '/layouts/site.html' }, { layout: '/layouts/auth.html' }), false);
  assert.equal(sameLayout(shell('site'), shell(), { layout: '/layouts/site.html' }, { layout: '/layouts/site.html' }), false);
});

test('sameLayout treats two pages without any layout information as the same (as before)', () => {
  assert.equal(sameLayout(shell(), shell(), {}, {}), true);
  assert.equal(sameLayout(shell(), shell(), { layout: null }, {}), true);
});

// Stand-ins: just enough of querySelectorAll and attributes for the asset and nonce helpers.
const node = (attributes) => ({
  getAttribute: (name) => attributes[name] ?? null,
  hasAttribute: (name) => name in attributes,
  setAttribute: (name, value) => (attributes[name] = value)
});
const tree = (matches) => ({ querySelectorAll: (selector) => matches[selector] || [] });

test('scriptUrls lists executable scripts only, resolved against the page they came from', () => {
  const root = tree({ 'script[src]': [node({ src: 'a.js' }), node({ src: '/data.json', type: 'application/json' }), node({ src: '/m.js', type: 'module' })] });
  assert.deepEqual(scriptUrls(root, 'https://site.test/x/page'), ['https://site.test/x/a.js', 'https://site.test/m.js']);
});

test('stylesheetUrls leaves out the links the swap manages itself', () => {
  const head = tree({ 'link[rel~="stylesheet"][href]': [node({ href: '/a.css' }), node({ href: '/b.css', 'data-wl-head': '' })] });
  assert.deepEqual(stylesheetUrls(head, 'https://site.test/'), ['https://site.test/a.css']);
});

test('only style blocks with the fetched response nonce get the document nonce', () => {
  const from = policyNonce("default-src 'self'; style-src 'self' 'nonce-bmV4dA=='");
  assert.equal(from, 'bmV4dA==');
  assert.equal(policyNonce("default-src 'self'"), null);
  const good = node({ nonce: from });
  const other = node({ nonce: 'injected' });
  adoptNonce(tree({ 'style[nonce]': [good, other] }), from, 'current');
  // Security audit LOW-13: the document's nonce goes into the element's slot, never into an attribute.
  assert.equal(good.nonce, 'current');
  assert.equal(good.getAttribute('nonce'), '');
  assert.equal(other.getAttribute('nonce'), 'injected');
  assert.equal(other.nonce, undefined);
});

test('the nonce is read from the directive that governs style blocks', () => {
  assert.equal(policyNonce("script-src 'nonce-c2NyaXB0'; style-src 'self' 'nonce-c3R5bGU='"), 'c3R5bGU=');
  assert.equal(policyNonce("script-src 'nonce-c2NyaXB0'; style-src 'self'"), null);
  assert.equal(policyNonce("default-src 'nonce-ZGVm'; script-src 'nonce-c2NyaXB0'"), 'ZGVm');
  assert.equal(policyNonce("style-src 'nonce-YQ=='; style-src-elem 'nonce-Yg=='"), 'Yg==');
});

test('pageUrl drops only the fragment (Back over an anchor jump is the same page)', () => {
  // Audit L33: Back after an in-page #anchor click fetched the page again and lost the visitor's input.
  assert.equal(pageUrl('https://site.test/a?q=1#top'), 'https://site.test/a?q=1');
  assert.equal(pageUrl('https://site.test/a?q=1'), 'https://site.test/a?q=1');
  assert.equal(pageUrl('https://site.test/a#'), 'https://site.test/a');
  assert.notEqual(pageUrl('https://site.test/a?q=1#x'), pageUrl('https://site.test/a?q=2#x'));
});
