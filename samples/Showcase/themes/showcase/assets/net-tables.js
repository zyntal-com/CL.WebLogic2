// Plays the values of the overviews on the page "Network": log lines, devices that come and go, and Wi-Fi that rises and falls.
(() => {
  const LINES = [
    ['info', 'dhcp', '192.168.10.64 given to Guest phone'], ['debug', 'dns', 'news.harbour.example answered in 9 ms'], ['info', 'wifi', 'Stock scanner 1 went from Shop to Storeroom'],
    ['debug', 'ntp', 'Clock corrected by 2 ms'], ['info', 'till', 'Till 2 sent 3 receipts to 10.0.0.12'], ['warning', 'wan', 'Answer from 203.0.113.1 took 388 ms'], ['info', 'vpn', 'Workshop sent 4.2 MB from 203.0.113.88'],
    ['debug', 'dhcp', 'Lease of 192.168.10.41 renewed'], ['info', 'camera', 'Movement in the yard'], ['error', 'backup', 'No answer from 192.168.10.12 after 3 tries'], ['info', 'wifi', 'Guest laptop left Harbour'], ['debug', 'dns', 'orders.harbour.example is 10.0.0.12, kept for 300 s']
  ];
  const HOSTS = [[64, 'used:Guest phone'], [12, 'used:Backup drive'], [68, 'free'], [45, 'used:Scale at the counter'], [65, 'used:Guest tablet'], [23, 'used:Camera, back door'], [64, 'offline'], [12, 'offline'], [68, 'used:Guest tablet'], [45, 'conflict:Scale at the counter, and an unknown device'], [65, 'free'], [23, 'offline'], [64, 'free']];
  const WIFI = { n1: -46, n2: -71, n3: -63, n4: -74, n5: -52, n6: -68, n7: -73 };
  const seen = (name) => [...document.querySelectorAll(`[data-wui="${name}"][data-wui-ready]`)].some((one) => {
    const box = one.closest('.wui-log, .wui-addresses, .wui-channels')?.getBoundingClientRect();
    return box && box.height > 0 && box.bottom > 0 && box.top < innerHeight;
  });
  const ready = () => {
    let n = 0;
    setInterval(() => {
      if (document.hidden) return;
      n++;
      if (seen('log')) {
        const [level, from, text] = LINES[(n * 5 + (n >> 3)) % LINES.length];
        wui.live.set('net.log', JSON.stringify({ time: Date.now(), level, from, text }));
      }
      if (n % 3 === 0 && seen('addresses')) {
        const [last, value] = HOSTS[(n / 3) % HOSTS.length];
        wui.live.set(`net.host.192.168.10.${last}`, value);
      }
      if (n % 2 === 0 && seen('channels')) wui.live.set(Object.fromEntries(Object.entries(WIFI).map(([name, dbm]) => [`net.wifi.${name}`, Math.round(dbm + (Math.random() - 0.5) * 6)])));
    }, 900);
  };
  if (window.wui) ready();
  else document.addEventListener('wui:ready', ready, { once: true });
})();
