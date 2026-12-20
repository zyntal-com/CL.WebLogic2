import { createNavigation } from '../navigation.js';
import { Bus } from '../core.js';
import { createUi } from '../ui.js';
import { assert, test, tick, setHtml } from './testkit.js';

test('Back over an in-page anchor jump does not fetch the page again', async (fixture) => {
  // Audit L33: popstate with { wl: true } re-fetched the page (losing unsaved input) when only the hash changed.
  setHtml(fixture, '<div data-wl-shell><input id="draft" value="unsaved"><h2 id="part-2">Part 2</h2></div>');
  const start = location.href;
  const bus = new Bus();
  const started = [];
  bus.on('navigate:start', (detail) => started.push(detail.url));
  const navigation = createNavigation({ bus, ui: createUi(), config: {}, beforeSwap: () => {}, afterSwap: () => {}, onConfig: () => {} });
  try {
    navigation.start();
    assert.equal(navigation.enabled, true);
    history.pushState(null, '', '#part-2'); // the in-page anchor click
    history.replaceState({ wl: true }, '', start.split('#')[0]); // Back to the page's own entry
    dispatchEvent(new PopStateEvent('popstate', { state: { wl: true } }));
    await tick();
    assert.deepEqual(started, []);
    assert.equal(fixture.querySelector('#draft').value, 'unsaved');
  } finally {
    history.replaceState(history.state, '', start);
  }
});
