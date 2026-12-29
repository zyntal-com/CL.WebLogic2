import { test } from 'node:test';
import assert from 'node:assert/strict';
import { isPage, queryUrl } from '../../src/CL.WebLogic/Client/src/forms.js';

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

test('a GET form navigates for a whole document only; an HTML snippet stays a result', () => {
  const answer = (data, headers = { 'Content-Type': 'text/html; charset=utf-8' }) => ({ data, response: { headers: new Headers(headers) } });
  assert.equal(isPage(answer('<!DOCTYPE html><html></html>')), true);
  assert.equal(isPage(answer('\ufeff\n<!-- a --> <!-- b -->\n<html lang="en">')), true);
  assert.equal(isPage(answer('<ul><li>result</li></ul>')), false);
  assert.equal(isPage(answer('<!-- <!doctype html> --><p>x</p>')), false);
  assert.equal(isPage(answer('<htmlx>')), false);
  assert.equal(isPage(answer('<!doctype html>', { 'Content-Type': 'text/html', 'X-WebLogic-Fragment': '1' })), false);
  assert.equal(isPage(answer({ ok: true }, { 'Content-Type': 'application/json' })), false);
});
