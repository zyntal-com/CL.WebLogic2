// Plays the values over time of the page "Network": traffic, answers of a ping, and now and then an hour of uptime.
(() => {
  const start = () => {
    const now = { down: 84, up: 14, read: 6, write: 31, dns: 12, warehouse: 38, router: 1.1 };
    const walk = (key, middle, step, least) => (now[key] = Math.max(least, now[key] + (Math.random() - 0.5) * step + (middle - now[key]) * 0.1));
    let [n, burst, broken, share] = [0, 0, 0, 0.4];
    setInterval(() => {
      if (document.hidden || !document.querySelector('#net-traffic')?.checkVisibility()) return;
      n++;
      // Somebody fetches the pictures of the new catalogue.
      if (n % 23 === 0) burst = 5;
      if (n % 41 === 0) broken = 3;
      const more = burst-- > 0 ? 90 + Math.random() * 40 : 0;
      wui.live.set({
        'play.wan.down': Math.round((walk('down', 84, 46, 8) + more) * 1e6),
        'play.wan.up': Math.round(walk('up', 14, 12, 2) * 1e6),
        'play.nas.down': Math.round(walk('read', 6, 6, 0.2) * 1e6),
        'play.nas.up': Math.round((walk('write', 31, 16, 1) + more / 5) * 1e6),
        'play.ping.dns': Math.round(walk('dns', 12, 4, 7)),
        'play.ping.warehouse': broken-- > 0 ? null : Math.round(walk('warehouse', 38, 18, 22) + (broken === -1 ? 80 : 0)),
        'play.ping.router': Number(walk('router', 1.1, 0.8, 0.3).toFixed(1))
      });
      // The till comes back, and its hour gets better by the minute. Here an hour takes a minute.
      if (n % 6 === 0) wui.live.set('play.till.now', (share = Math.min(1, share + 0.06)));
      if (n % 60 === 0) wui.live.set('play.till.hour', (share = 1));
    }, 1000);
  };
  if (globalThis.wui) start();
  else document.addEventListener('wui:ready', start, { once: true });
})();
