/*
 * The site's own script. Everything on the site also works without it; it makes choosing a look instant
 * and keeps the overview up to date.
 */
(function () {
  const root = document.documentElement;
  const calm = matchMedia('(prefers-reduced-motion: reduce)');

  /** Shows the chosen look and marks it wherever it can be chosen. */
  function show(name, value, button) {
    if (name === 'theme') {
      wui.theme.set(value);
      const title = value[0].toUpperCase() + value.slice(1);
      document.querySelectorAll('[data-look-title]').forEach((node) => { node.textContent = title; });
      const about = document.querySelector('[data-look-about]');
      if (about && button.dataset.about) {
        about.querySelector('[data-about]').textContent = button.dataset.about;
        about.querySelector('[data-good]').textContent = button.dataset.good;
      }
    } else if (name === 'size') wui.theme.size(value);
    else wui.theme.scheme(value);
    document.querySelectorAll(`[data-look] [name="${name}"]`).forEach((other) => {
      const on = other.value === value;
      if (other.hasAttribute('aria-pressed')) other.setAttribute('aria-pressed', String(on));
      else if (on) other.setAttribute('aria-current', 'true');
      else other.removeAttribute('aria-current');
    });
  }

  /** The new look opens as a circle from the button. */
  function reveal(change, button) {
    if (!document.startViewTransition || calm.matches) return change();
    const box = button.checkVisibility() ? button.getBoundingClientRect() : { x: 0, y: 0, width: 0, height: 0 };
    const [x, y] = [box.x + box.width / 2, box.y + box.height / 2];
    const far = Math.hypot(Math.max(x, innerWidth - x), Math.max(y, innerHeight - y));
    const transition = document.startViewTransition(change);
    transition.ready.then(() => root.animate({ clipPath: [`circle(0 at ${x}px ${y}px)`, `circle(${far}px at ${x}px ${y}px)`] }, { duration: 420, easing: 'ease-out', pseudoElement: '::view-transition-new(root)' }), () => {});
    transition.finished.catch(() => {});
  }

  function install(wl) {
    document.addEventListener('submit', (event) => {
      const button = event.submitter;
      if (!event.target.matches('[data-look]') || !button?.name || !globalThis.wui) return;
      event.preventDefault();
      reveal(() => show(button.name, button.value, button), button);
      wl.http.request('/look', { method: 'POST', form: new URLSearchParams({ [button.name]: button.value }), key: 'look' })
        .catch(() => wl.ui.toast('Your choice could not be saved. It lasts until you leave.', 'warning'));
    });
    // A search is a page of its own: the same address as without a script, only without the reload.
    document.addEventListener('submit', (event) => {
      if (!event.target.matches('form[data-search]')) return;
      event.preventDefault();
      const words = [...new FormData(event.target)].filter(([, value]) => value !== '');
      wl.navigate(event.target.getAttribute('action') + (words.length ? '?' + new URLSearchParams(words) : ''));
    });

    // An order pulled to another column in some window moves here as well.
    wl.realtime.subscribe('showcase.moved', ({ data }) => {
      const card = document.querySelector(`.site-lanes [data-id="${CSS.escape(String(data.id))}"]`);
      const lane = document.querySelector(`.site-lanes [data-list="${CSS.escape(String(data.to))}"]`);
      if (card && lane && card.parentElement !== lane && !('moving' in card.dataset)) lane.prepend(card);
      count();
    });
    const count = () => document.querySelectorAll('.site-lanes [data-count]').forEach((badge) => { badge.textContent = document.querySelectorAll(`.site-lanes [data-list="${badge.dataset.count}"] > [data-id]`).length; });
    document.addEventListener('wui:drop', () => setTimeout(count));
    document.addEventListener('wui:dropfailed', count);

    // A note left in some window. Only text nodes are made of it.
    wl.realtime.subscribe('showcase.note', ({ data }) => {
      const list = document.getElementById('desk-notes');
      if (!list) return;
      const made = (name, className, text) => Object.assign(document.createElement(name), { className, textContent: text ?? '' });
      const by = made('p', 'wui-message-by');
      by.append(made('span', '', String(data.at)));
      const body = made('div', '');
      body.append(by, made('p', 'wui-bubble', String(data.text)));
      const item = made('li', 'wui-message');
      item.append(body);
      list.append(item);
      while (list.children.length > 20) list.firstElementChild.remove();
    });

    // Orders changed somewhere: load the list of what happened again.
    wl.modules.define('activity', (element) => wl.realtime.subscribe('showcase.orders', () => {
      const widget = element.querySelector('[data-wl-refresh]');
      if (widget) wl.widgets.refresh(widget);
    }));
    wl.realtime.subscribe('showcase.orders', ({ data }) => {
      if (data.aloud && !document.hasFocus()) wl.ui.toast(data.message, 'info');
    });
  }
  if (globalThis.WebLogic) install(globalThis.WebLogic);
  else (globalThis.WebLogicPending ??= []).push(install);

  // The components page: buttons with nothing behind them still answer.
  document.addEventListener('click', ({ target }) => {
    const button = target.closest?.('button');
    if (!button) return;
    if (button.matches('.wui-chip .wui-close')) button.closest('.wui-chip').remove();
    else if (button.matches('[type="button"][aria-pressed]') && button.closest('.wui-join')) button.closest('.wui-join').querySelectorAll('button').forEach((other) => other.setAttribute('aria-pressed', String(other === button)));
    else if (button.matches('[data-demo="celebrate"]')) wui.celebrate(button);
    else if (button.matches('[data-demo="notify"]')) wui.notify('This is what a message looks like.', { tone: 'success', action: { text: 'Undo' } });
  });

  // The components page shows what a drop sends.
  document.addEventListener('wui:drop', ({ detail }) => {
    const { item, ...sent } = detail;
    const place = document.querySelector('#drag-sent');
    if (!place || !item.closest('#drag-a, #drag-b')) return;
    place.textContent = JSON.stringify(sent, null, 1);
    if (sent.to === 'bin') item.remove();
  });

  // Charts: a made-up wind, and movements once more.
  {
    let wind = 7;
    setInterval(() => {
      if (document.hidden || !document.querySelector('#t-live')?.checkVisibility()) return;
      wind = Math.max(1, wind + (Math.random() - 0.5) * 1.6);
      wui.live.set({ 'demo.wind': Number(wind.toFixed(1)), 'demo.gust': Number((wind + 1 + Math.random() * 3).toFixed(1)) });
    }, 700);
    document.addEventListener('click', ({ target }) => {
      if (!target.closest?.('[data-demo="replay"]')) return;
      document.querySelectorAll('#moves figure').forEach(async (figure) => (await wui.chart(figure)).animate(true));
    });
  }
})();
