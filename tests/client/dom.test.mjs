import { test } from 'node:test';
import assert from 'node:assert/strict';
import { isExecutableScript } from '../../src/CL.WebLogic/Client/src/dom.js';

const script = (type) => ({ getAttribute: (name) => (name === 'type' ? type : null) });

test('only known data script types are inert; every other type counts as code', () => {
  // Security review: a deny-list missed text/jscript, application/x-javascript, importmap, ...
  for (const type of [null, '', 'text/javascript', 'module', 'text/jscript', 'application/x-javascript', 'application/ecmascript', 'importmap', 'TEXT/JAVASCRIPT ']) {
    assert.equal(isExecutableScript(script(type)), true, String(type));
  }
  for (const type of ['application/json', 'application/ld+json', ' Application/JSON ', 'application/json; charset=utf-8', 'text/template']) {
    assert.equal(isExecutableScript(script(type)), false, type);
  }
});

test('el refuses srcdoc like on* attributes', async () => {
  // Audit L38: defuse() dropped srcdoc but el() set it (a whole document, scripts included).
  const { el } = await import('../../src/CL.WebLogic/Client/src/dom.js');
  const attributes = new Map();
  globalThis.document = { createElement: () => ({ setAttribute: (name, value) => attributes.set(name, value), appendChild() {} }) };
  try {
    assert.throws(() => el('iframe', { srcdoc: '<script>alert(1)</script>' }), /srcdoc/);
    assert.throws(() => el('iframe', { SrcDoc: '<p>x</p>' }), /SrcDoc/);
    assert.equal(attributes.size, 0);
    el('iframe', { title: 'ok' });
    assert.equal(attributes.get('title'), 'ok');
  } finally {
    delete globalThis.document;
  }
});
