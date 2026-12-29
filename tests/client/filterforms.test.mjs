import { test } from 'node:test';
import assert from 'node:assert/strict';
import { filterUrl } from '../../src/CL.WebLogic/Client/src/filterforms.js';

test('a filter address leaves empty fields and the CSRF token out', () => {
  const data = new FormData();
  data.append('q', '');
  data.append('room', 'kitchen');
  data.append('kind', '');
  data.append('tag', '0');
  data.append('__wl_csrf', 'secret');
  assert.equal(filterUrl('/devices?old=1', data, 'https://site.test/page', '__wl_csrf'), 'https://site.test/devices?room=kitchen&tag=0');
  assert.equal(filterUrl('/devices', new FormData(), 'https://site.test/page', '__wl_csrf'), 'https://site.test/devices');
});
