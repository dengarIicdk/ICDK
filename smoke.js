// Прогон лаунчера по маршрутам в живом Edge через CDP:
// собирает ошибки JS и проверяет, что на каждом экране есть ожидаемые блоки.
const port = 9334;
const base = process.env.BASE || 'http://127.0.0.1:17890';
const { spawn } = require('node:child_process');
const edge = 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe';
const proc = spawn(edge, ['--headless=new', '--disable-gpu', `--remote-debugging-port=${port}`,
  '--window-size=1500,1032', '--hide-scrollbars', 'about:blank'], { stdio: 'ignore' });
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

const routes = [
  ['#/', 'герои', () => document.querySelectorAll('#screen .hero-card').length],
  ['#/world', 'мир', () => document.querySelectorAll('#screen .hero-card, #screen .world-card').length],
  ['#/hero/axe', 'герой axe', () => document.querySelectorAll('.items-row .item').length],
  ['#/hero/morphling', 'герой morphling', () => document.querySelectorAll('.items-row .item').length],
  ['#/hero/legion_commander', 'герой legion', () => document.querySelectorAll('.items-row .item').length],
];

(async () => {
  let page;
  for (let i = 0; i < 40; i++) {
    try {
      const list = await (await fetch(`http://127.0.0.1:${port}/json/list`)).json();
      page = list.find((t) => t.type === 'page');
      if (page) break;
    } catch { /* ждём */ }
    await sleep(300);
  }
  if (!page) throw new Error('CDP не ответил');

  const ws = new WebSocket(page.webSocketDebuggerUrl);
  let id = 0;
  const pending = new Map();
  const errors = [];
  const sends = (method, params = {}) => new Promise((resolve, reject) => {
    const mid = ++id;
    pending.set(mid, { resolve, reject });
    ws.send(JSON.stringify({ id: mid, method, params }));
  });
  ws.onmessage = (ev) => {
    const msg = JSON.parse(ev.data);
    if (msg.id && pending.has(msg.id)) {
      const { resolve, reject } = pending.get(msg.id);
      pending.delete(msg.id);
      msg.error ? reject(new Error(JSON.stringify(msg.error))) : resolve(msg.result);
      return;
    }
    if (msg.method === 'Runtime.exceptionThrown') {
      errors.push('exception: ' + (msg.params.exceptionDetails.exception?.description || msg.params.exceptionDetails.text));
    }
    if (msg.method === 'Runtime.consoleAPICalled' && msg.params.type === 'error') {
      errors.push('console.error: ' + msg.params.args.map((a) => a.value ?? a.description ?? '').join(' '));
    }
    if (msg.method === 'Log.entryAdded' && msg.params.entry.level === 'error') {
      errors.push('log: ' + msg.params.entry.text);
    }
  };
  await new Promise((r) => { ws.onopen = r; });
  await sends('Page.enable');
  await sends('Runtime.enable');
  await sends('Log.enable');

  await sends('Page.navigate', { url: base + '/#/' });
  await sleep(4000);
  for (let i = 0; i < 90; i++) {
    const ready = await sends('Runtime.evaluate', { expression: '!!document.querySelector("#screen .hero-card")', returnByValue: true });
    if (ready.result.value) break;
    await sleep(1000);
  }

  const rows = [];
  for (const [hash, name, probe] of routes) {
    errors.length = 0;
    await sends('Runtime.evaluate', { expression: `location.hash = ${JSON.stringify(hash)}` });
    await sleep(2500);
    const out = await sends('Runtime.evaluate', { expression: `(${probe.toString()})()`, returnByValue: true });
    rows.push({ name, count: out.result.value ?? 'ERR', errors: [...errors] });
  }

  // вкладки внутри страницы героя: переключение полок
  await sends('Runtime.evaluate', { expression: 'location.hash = "#/hero/axe"' });
  await sleep(2500);
  errors.length = 0;
  const tabs = await sends('Runtime.evaluate', {
    expression: `(async () => {
      const out = [];
      const tabs = [...document.querySelectorAll('.shelf-tab')];
      for (const tab of tabs.slice(0, 6)) {
        tab.click();
        await new Promise((r) => setTimeout(r, 350));
        out.push([tab.textContent.trim().split('\\n')[0], document.querySelectorAll('.items-row .item').length]);
      }
      return JSON.stringify({ tabs: tabs.length, cards: out });
    })()`, returnByValue: true, awaitPromise: true,
  });

  for (const row of rows) {
    console.log(`${row.name.padEnd(18)} элементов=${String(row.count).padEnd(5)} ошибок=${row.errors.length}`);
    for (const e of row.errors) console.log('    ' + e);
  }
  console.log('полки axe:', tabs.result.value);
  console.log('всего JS-ошибок:', rows.reduce((n, r) => n + r.errors.length, 0));

  ws.close();
  proc.kill();
  process.exit(0);
})().catch((e) => { console.error('ERR', e.message); proc.kill(); process.exit(1); });
