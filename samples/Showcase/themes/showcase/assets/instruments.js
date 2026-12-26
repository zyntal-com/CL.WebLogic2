// Plays the devices of the page "Controls": values that change by themselves, and answers a server would give.
(() => {
  // Tabs that are links to other pages: here there are none, so the one that was pressed becomes the current one.
  document.addEventListener('click', (event) => {
    const tab = event.target.closest?.('nav.wui-tabs:not([data-wui]) > .wui-tab[href^="#tabs-"]');
    if (!tab) return;
    event.preventDefault();
    tab.parentElement.querySelectorAll('[aria-current]').forEach((other) => other.removeAttribute('aria-current'));
    tab.setAttribute('aria-current', 'page');
  });

  const ready = () => {
    const code = (value) => new Promise((resolve, reject) => setTimeout(() => (value === '1234' ? resolve({ message: 'The code is right.' }) : reject(new Error('That is not the code. Try 1234.'))), 500));
    wui.way('play', (changes) => ('code' in changes ? code(String(changes.code)) : new Promise((resolve) => setTimeout(resolve, 500))));
    const now = { turn: 225, speed: 7, uv: 4, air: 60, meter: 12345.6, inside: 21.2 };
    const by = (key, step, min, max) => { now[key] = Math.min(max, Math.max(min, now[key] + (Math.random() - 0.5) * 2 * step)); return Number(now[key].toFixed(1)); };
    let n = 0;
    setInterval(() => {
      if (document.hidden || ![...document.querySelectorAll('[data-instruments]')].some((one) => one.checkVisibility())) return;
      n++;
      wui.live.set({ 'play.turn': by('turn', 18, -720, 720), 'play.speed': by('speed', 1, 0, 24), 'play.uv': by('uv', 0.5, 0, 11), 'play.air': by('air', 9, 5, 190), 'play.meter': Number((now.meter += 0.3).toFixed(1)), 'play.inside': by('inside', 0.15, 17, 26) });
      if (n % 5 === 0) wui.live.set({ 'play.motion': n % 10 === 0, 'play.door': n % 15 === 0 });
      if (n === 8) wui.live.set({ 'play.leak': true, 'play.events': 'danger: Water under the kitchen sink' });
      if (n === 16) wui.live.set({ 'play.leak': false, 'play.events': 'success: The kitchen floor is dry again' });
    }, 1500);
  };
  if (globalThis.wui) ready();
  else document.addEventListener('wui:ready', ready, { once: true });
})();
