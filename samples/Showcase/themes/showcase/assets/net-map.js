// Plays the network of the map: loads that wander, and now and then a device that is slow or away.
(() => {
  const ready = () => {
    const loads = { router: 46, switch: 58, till1: 6, till2: 9, nas: 72, office: 24, shop: 35, handheld: 12, screen: 41, music: 5, yard: 18, cam1: 28, cam2: 11, heat: 2, guest: 22 };
    let n = 0;
    let timer = 0;
    const tick = () => {
      if (document.hidden) return;
      n++;
      const values = {};
      for (const [id, at] of Object.entries(loads)) {
        loads[id] = Math.min(96, Math.max(1, at + (Math.random() - 0.5) * Math.max(4, at * 0.3)));
        values[`shop.${id}.load`] = Math.round(loads[id]);
      }
      if (n % 9 === 4) values['shop.till2.state'] = 'slow';
      if (n % 9 === 7) values['shop.till2.state'] = 'up';
      if (n % 14 === 10) values['shop.printer.state'] = 'up';
      if (n % 14 === 0) values['shop.printer.state'] = 'down';
      wui.live.set(values);
    };
    const seen = new Set();
    const watch = new IntersectionObserver((entries) => {
      for (const { target, isIntersecting } of entries) isIntersecting ? seen.add(target) : seen.delete(target);
      if (seen.size && !timer) timer = setInterval(tick, 1500);
      else if (!seen.size) timer = clearInterval(timer) || 0;
    });
    for (const id of ['n-map-tree', 'n-map-ring']) {
      const section = document.getElementById(id);
      if (section) watch.observe(section);
    }
  };
  if (globalThis.wui) ready();
  else document.addEventListener('wui:ready', ready, { once: true });
})();
