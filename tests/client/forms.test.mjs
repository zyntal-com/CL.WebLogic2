import { test } from 'node:test';
import assert from 'node:assert/strict';
import { queryUrl } from '../../src/CL.WebLogic/Client/src/forms.js';

test('GET forms put their values in the query string, never the CSRF token', () => {
  // Audit L35: fetch refuses a GET with a FormData body, so every method="get" form failed.
  const data = new FormData();
  data.append('q', 'a b&c');
  data.append('tag', 'x');
  data.append('tag', 'y');
  data.append('__wl_csrf', 'secret');
  data.append('file', new File(['bytes'], 'report.pdf'));
  const url = queryUrl('/search?old=1#results', data, 'https://site.test/page', '__wl_csrf');
  assert.equal(url, 'https://site.test/search?q=a+b%26c&tag=x&tag=y&file=report.pdf#results');
  assert.equal(queryUrl('find', new FormData(), 'https://site.test/dir/page', '__wl_csrf'), 'https://site.test/dir/find');
});
