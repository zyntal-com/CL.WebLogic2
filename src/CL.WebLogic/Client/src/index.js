/**
 * WebLogic client entry: builds the runtime from the page configuration, exposes it as
 * `WebLogic` (also on globalThis) and starts it when the DOM is ready.
 */
import { Bus, readConfig, takeFlash } from './core.js';
import { createCommands } from './commands.js';
import { createDashboard } from './dashboard.js';
import { createFilterForms } from './filterforms.js';
import { append, el, parseHtml, qs, qsa, readJson, setBusy, swap } from './dom.js';
import { createForms } from './forms.js';
import { createHttp } from './http.js';
import { createModules } from './modules.js';
import { createNavigation } from './navigation.js';
import { createPasskeys } from './passkeys.js';
import { bindRanges } from './range.js';
import { createReauthentication } from './reauth.js';
import { createRealtime } from './realtime.js';
import { createSave } from './save.js';
import { createUi } from './ui.js';
import { isLocalUrl, isSameOrigin } from './url.js';
import { validateAll, validateField } from './validation.js';
import { createWidgets } from './widgets.js';

function create() {
  const config = readConfig(document);
  const bus = new Bus();
  const ui = createUi({ config });
  // navigate comes later; a request can only be refused once everything is here.
  const refused = createReauthentication({ bus, config, navigate: (url) => navigate(url) });
  const http = createHttp({ config, onRefused: refused });
  const api = {};
  const modules = createModules(api);
  const enhance = (root) => {
    forms.bind(root);
    widgets.bind(root);
    passkeys.bind(root);
    dashboard.bind(root);
    save.bind(root);
    bindRanges(root);
    modules.mount(root);
  };
  const navigation = createNavigation({
    bus,
    ui,
    config,
    beforeSwap: (shell) => {
      ui.dismiss();
      passkeys.stopAutofill();
      modules.unmount(shell);
    },
    afterSwap: (shell) => enhance(shell),
    onConfig: (next) => {
      Object.assign(config, next);
      showFlash();
    }
  });
  const showFlash = () => {
    const flash = takeFlash(config);
    if (flash) ui.toast(flash.message, flash.variant);
  };
  const navigate = (url, options) => navigation.navigate(url, options);
  const commands = createCommands({ ui, navigate, swap, enhance, unmount: modules.unmount });
  const forms = createForms({ http, ui, commands, bus, navigate, config, mount: modules.mount, unmount: modules.unmount });
  const widgets = createWidgets({ http, commands, ui, bus, config, swap, enhance, unmount: modules.unmount });
  const save = createSave({ http, ui, commands, bus, config });
  const dashboard = createDashboard({ http, ui, bus, config, swap, enhance, unmount: modules.unmount });
  const realtime = createRealtime({ bus, config });
  const passkeys = createPasskeys({ http, ui, bus, commands, navigate, config });
  const filterForms = createFilterForms({ navigate, config });
  let started = false;

  function start() {
    if (started) return;
    started = true;
    for (const install of (globalThis.WebLogicPending || []).splice(0)) {
      try {
        install(api);
      } catch (error) {
        console.error(error); // one broken page script must not take forms and navigation with it
      }
    }
    navigation.start();
    filterForms.start();
    enhance(document.body);
    showFlash();
    if (config.realtime && config.realtime.autoConnect) realtime.connect();
    bus.emit('ready', api);
    document.dispatchEvent(new CustomEvent('wl:ready', { detail: api }));
  }

  Object.assign(api, {
    version: config.version,
    config,
    bus,
    on: (type, handler) => bus.on(type, handler),
    http,
    ui,
    dom: { el, append, qs, qsa, parseHtml, swap, readJson, setBusy },
    modules: { define: modules.define, mount: modules.mount, unmount: modules.unmount },
    commands: { run: commands.run },
    forms: { bind: forms.bind, submit: forms.submit, validate: forms.validate, readValues: forms.readValues, refresh: forms.refresh, addItem: forms.addItem },
    validation: { validateField, validateAll },
    save: save.save,
    widgets: { action: widgets.action, refresh: widgets.refresh },
    dashboard: { setEditing: dashboard.setEditing, save: dashboard.save, reload: dashboard.reload, add: dashboard.add, remove: dashboard.remove, move: dashboard.move, readLayout: dashboard.readLayout },
    realtime,
    passkeys,
    navigate,
    enhance,
    url: { isLocalUrl, isSameOrigin },
    start
  });
  return Object.freeze(api);
}

/** The WebLogic runtime (null outside a browser). */
export const WebLogic = typeof document === 'undefined' ? null : create();

if (WebLogic) {
  globalThis.WebLogic = WebLogic;
  // Deferred and module scripts run before DOMContentLoaded, so scripts after this one (UI handlers) are in time for the
  // first toast. "load" covers a script that was added after DOMContentLoaded.
  if (document.readyState === 'complete') queueMicrotask(() => WebLogic.start());
  else {
    document.addEventListener('DOMContentLoaded', () => WebLogic.start(), { once: true });
    globalThis.addEventListener('load', () => WebLogic.start(), { once: true });
  }
}
