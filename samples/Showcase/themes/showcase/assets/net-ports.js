// Plays the switches and the cabinet of the page "Network": traffic, a camera that comes back, a router that gets warm.
(() => {
  const ready = () => {
    const shown = (id) => document.getElementById(id)?.checkVisibility();
    const near = (value, step, min, max) => Math.min(max, Math.max(min, value + (Math.random() - 0.5) * 2 * step));
    const load = {};
    const middle = { 'shop-switch': { 1: 22, 2: 9, 3: 2, 4: 2, 7: 58, 8: 31, 9: 12, 11: 44, 12: 41, 13: 38, 15: 4, 16: 17, 19: 6, F1: 35 }, 'store-switch': { 1: 35, 2: 64, 3: 8, 5: 5 } };
    let [n, traffic, heat, work] = [0, 312, 34, 38];
    setInterval(() => {
      if (document.hidden) return;
      const values = {};
      if (shown('net-switch') || shown('net-small-switch')) {
        for (const [name, ports] of Object.entries(middle)) for (const [port, about] of Object.entries(ports)) {
          const key = `${name}.${port}.load`;
          load[key] = near(load[key] ?? about, about / 5 + 1, about / 3, Math.min(98, about * 1.7));
          values[key] = Math.round(load[key]);
        }
      }
      if (shown('net-switch')) {
        // The camera in the back yard: a fault, off for a moment, back again, and later the fault once more.
        const step = n % 40;
        if (step === 6) values['shop-switch.14.state'] = 'off';
        if (step === 9) Object.assign(values, { 'shop-switch.14.state': 'up', 'shop-switch.14.speed': 100, 'shop-switch.14.poe': 6.1, 'shop-switch.14.load': 36 });
        if (step === 34) values['shop-switch.14.state'] = 'error';
      }
      if (shown('net-cabinet')) {
        traffic = near(traffic, 40, 90, 840);
        heat = near(heat, 0.6, 31, 38);
        work = near(work, 5, 12, 88);
        Object.assign(values, { 'cabinet.router.value': `${Math.round(traffic)} Mbit/s`, 'cabinet.recorder.temperature': Math.round(heat), 'cabinet.server.value': `${Math.round(work)} %` });
      }
      n++;
      wui.live.set(values);
    }, 1500);
  };
  if (globalThis.wui) ready();
  else document.addEventListener('wui:ready', ready, { once: true });
})();
