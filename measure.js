// Меряет геометрию страницы героя в живом Edge через CDP.
// Запуск: node measure.js <url> [js-выражение]
const url = process.argv[2] || 'http://127.0.0.1:17890/#/hero/legion_commander';
const expr = process.argv[3] || `(() => {
  const q = (s) => document.querySelector(s);
  const pane = q('.preview-pane'), slots = q('#hero-slots'), grid = q('.hero-slots-grid');
  const last = grid && grid.lastElementChild;
  return JSON.stringify({
    win: innerWidth + 'x' + innerHeight,
    pane: pane && [pane.clientHeight, pane.scrollHeight],
    slots: slots && [slots.clientHeight, slots.scrollHeight],
    grid: grid && Math.round(grid.getBoundingClientRect().height),
    lastSlotBottom: last && Math.round(last.getBoundingClientRect().bottom),
    paneBottom: pane && Math.round(pane.getBoundingClientRect().bottom),
    cards: document.querySelectorAll('.items-row .item').length,
    rowH: (() => { const c = q('.items-row .item'); return c ? Math.round(c.getBoundingClientRect().height) : 0; })(),
    perRow: (() => {
      const row = q('.items-row'); if (!row) return 0;
      const items = [...row.children]; if (!items.length) return 0;
      const top = Math.round(items[0].getBoundingClientRect().top);
      return items.filter((i) => Math.round(i.getBoundingClientRect().top) === top).length;
    })(),
  });
})()`;

const port = 9333;
const { spawn } = require('node:child_process');
const edge = 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe';
const proc = spawn(edge, ['--headless=new', '--disable-gpu', `--remote-debugging-port=${port}`,
  `--window-size=${process.env.WS || '1500,940'}`, '--hide-scrollbars', 'about:blank'], { stdio: 'ignore', detached: false });

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

async function targets() {
  for (let i = 0; i < 40; i++) {
    try {
      const res = await fetch(`http://127.0.0.1:${port}/json/list`);
      const list = await res.json();
      const page = list.find((t) => t.type === 'page');
      if (page) return page;
    } catch { /* ещё не поднялся */ }
    await sleep(300);
  }
  throw new Error('CDP не ответил');
}

(async () => {
  const page = await targets();
  const ws = new WebSocket(page.webSocketDebuggerUrl);
  let id = 0;
  const pending = new Map();
  const send = (method, params = {}) => new Promise((resolve, reject) => {
    const msgId = ++id;
    pending.set(msgId, { resolve, reject });
    ws.send(JSON.stringify({ id: msgId, method, params }));
  });
  ws.onmessage = (ev) => {
    const msg = JSON.parse(ev.data);
    if (msg.id && pending.has(msg.id)) {
      const { resolve, reject } = pending.get(msg.id);
      pending.delete(msg.id);
      msg.error ? reject(new Error(JSON.stringify(msg.error))) : resolve(msg.result);
    }
  };
  await new Promise((r) => { ws.onopen = r; });
  await send('Page.enable');
  await send('Runtime.enable');
  await send('Page.navigate', { url });
  await sleep(6000);
  for (let i = 0; i < 60; i++) {
    const r = await send('Runtime.evaluate', { expression: 'document.querySelectorAll(".items-row .item").length', returnByValue: true });
    if (r.result.value > 0) break;
    await sleep(1000);
  }
  if (process.env.PRE) {
    await send('Runtime.evaluate', { expression: process.env.PRE, returnByValue: true });
    await sleep(600);
  }
  const out = await send('Runtime.evaluate', { expression: expr, returnByValue: true, awaitPromise: true });
  console.log(out.result.value ?? JSON.stringify(out.result));
  if (process.env.SHOT) {
    const shot = await send('Page.captureScreenshot', { format: 'png' });
    require('node:fs').writeFileSync(process.env.SHOT, Buffer.from(shot.data, 'base64'));
    console.log('shot -> ' + process.env.SHOT);
  }
  ws.close();
  proc.kill();
  process.exit(0);
})().catch((err) => { console.error('ERR', err.message); proc.kill(); process.exit(1); });
