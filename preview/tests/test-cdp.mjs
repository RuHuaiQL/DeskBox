/* 原型自检：通过 CDP 驱动无头 Chrome，验证关键交互没有运行时错误 */
const base = 'http://127.0.0.1:9222';
const targets = await (await fetch(`${base}/json`)).json();
const page = targets.find((t) => t.type === 'page');
if (!page) throw new Error('找不到页面目标');

const ws = new WebSocket(page.webSocketDebuggerUrl);
const pending = new Map();
const errors = [];
let seq = 0;

ws.onmessage = (ev) => {
  const m = JSON.parse(ev.data);
  if (m.id) {
    const cb = pending.get(m.id);
    if (cb) { pending.delete(m.id); cb(m); }
    return;
  }
  if (m.method === 'Runtime.exceptionThrown') {
    const d = m.params.exceptionDetails;
    errors.push(d.exception?.description || d.text || 'unknown exception');
  }
  if (m.method === 'Runtime.consoleAPICalled' && m.params.type === 'error') {
    errors.push(m.params.args.map((a) => a.value ?? a.description ?? '').join(' '));
  }
};

await new Promise((resolve, reject) => {
  ws.onopen = resolve;
  ws.onerror = reject;
});

function send(method, params = {}) {
  return new Promise((resolve) => {
    const id = ++seq;
    pending.set(id, resolve);
    ws.send(JSON.stringify({ id, method, params }));
  });
}

async function evaluate(expression) {
  const r = await send('Runtime.evaluate', {
    expression,
    awaitPromise: true,
    returnByValue: true,
  });
  if (r.result?.exceptionDetails) {
    return { error: r.result.exceptionDetails.exception?.description || r.result.exceptionDetails.text };
  }
  return r.result?.result?.value;
}

await send('Runtime.enable');
await send('Page.enable');
await send('Page.reload', { ignoreCache: true });
await new Promise((r) => setTimeout(r, 1400));

const results = {};

results.initialTiles = await evaluate("document.querySelectorAll('.tile').length");
results.tabCount = await evaluate("document.querySelectorAll('.tab').length");
results.switchToTools = await evaluate(`(() => {
  document.querySelector('[data-cat="c_tools"]').click();
  return document.querySelectorAll('.tile').length;
})()`);

results.searchWechat = await evaluate(`(() => {
  document.querySelector('[data-cat="c_common"]').click();
  const i = document.querySelector('#search');
  i.value = '微';
  i.dispatchEvent(new Event('input', { bubbles: true }));
  return Array.from(document.querySelectorAll('.tile-name')).map(n => n.textContent);
})()`);

results.clearSearchTiles = await evaluate(`(() => {
  document.querySelector('#clearSearch').click();
  return document.querySelectorAll('.tile').length;
})()`);

results.contextMenu = await evaluate(`(() => {
  document.querySelector('.tile').dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: 700, clientY: 380 }));
  const n = document.querySelectorAll('.menu-item').length;
  closeMenu();
  return n;
})()`);

results.settingsRows = await evaluate(`(() => {
  openSettings();
  const n = document.querySelectorAll('.set-row').length;
  backToLibrary(false);
  return n;
})()`);

results.newCategoryDialog = await evaluate(`(() => {
  newCategory();
  const has = !!document.querySelector('#dlgInput');
  closeModal();
  return has;
})()`);

results.wizardSteps = await evaluate(`(() => {
  openWizard();
  const step0 = !!document.querySelector('.wiz-hero');
  document.querySelector('[data-wiz-next]').click();
  const scanRows = document.querySelectorAll('[data-wiz-item]').length;
  document.querySelector('[data-wiz-next]').click();
  const options = document.querySelectorAll('[data-wiz-opt]').length;
  closeWizard();
  return { step0, scanRows, options };
})()`);

results.hideDesktopIcons = await evaluate(`(() => {
  setDesktopIcons(true, true);
  const hidden = document.querySelector('#desktopIcons').classList.contains('hidden');
  setDesktopIcons(false, true);
  return hidden;
})()`);

results.themeSwitch = await evaluate(`(() => {
  state.theme = 'dark'; applyTheme();
  const dark = document.documentElement.dataset.theme;
  state.theme = 'light'; applyTheme();
  const light = document.documentElement.dataset.theme;
  state.theme = 'system'; applyTheme();
  return { dark, light };
})()`);

results.persistedKeys = await evaluate("Object.keys(JSON.parse(localStorage.getItem('deskbox-preview-v1') || '{}')).length");
results.errors = errors;

console.log(JSON.stringify(results, null, 2));
ws.close();
