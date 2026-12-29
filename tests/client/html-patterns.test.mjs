import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

// The same list the server's converter is tested with: browsers compile pattern="…" with the "v" flag.
const cases = JSON.parse(readFileSync(new URL('./html-patterns.json', import.meta.url), 'utf8'));

test('converted patterns compile as a browser compiles them and accept what .NET accepts', () => {
  for (const { net, html, yes = [], no = [] } of cases) {
    if (html === null) continue;
    const regex = new RegExp(`^(?:${html})$`, 'v');
    for (const value of yes) assert.ok(regex.test(value), `${net} should accept ${value}`);
    for (const value of no) assert.ok(!regex.test(value), `${net} should refuse ${value}`);
  }
});
