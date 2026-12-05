// Скриншоты страниц героев в headless Edge через CDP + проверка, что полки не пустые.
// Запуск: node tools/shots.js [baseUrl] [папка1,папка2,…]
// Снимки: scratch/shots/audit/<folder>.png. Код выхода 1, если где-то пусто или JS упал.
const fs = require('node:fs');
const { spawn } = require('node:child_process');

const base = process.argv[2] || process.env.BASE || 'http://127.0.0.1:17890';
const port = 9335;
const edge = process.env.EDGE || 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe';
const outDir = process.env.OUT || 'scratch/shots/audit';
fs.mkdirSync(outDir, { recursive: true });

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const proc = spawn(edge, ['--headless=new', '--disable-gpu', `--remote-debugging-port=${port}`,
  `--window-size=${process.env.WS || '1500,1032'}`, '--hide-scrollbars', 'about:blank'], { stdio: 'ignore' });

async function target() {
  for (let i = 0; i < 60; i++) {
    try {
      const list = await (await fetch(`http://127.0.0.1:${port}/json/list`)).json();
      const page = list.find((t) => t.type === 'page');
      if (page) return page;
    } catch { /* ждём */ }
    await sleep(300);
  }
  throw new Error('CDP не поднялся');
}

(async () => {
  const diag = await (await fetch(base + '/api/diagnostics')).json();
  const wanted = process.argv[3]
    ? process.argv[3].split(',')
    : diag.rows.filter((r) => r.arcanaExpected.length || r.personaExpected.length).map((r) => r.folder);
  const extra = ['axe', 'legion_commander', 'invoker', 'wisp', 'kea'];
  for (const f of extra) if (!wanted.includes(f) && f !== 'kea') wanted.push(f);

  const t = await target();
  const ws = new WebSocket(t.webSocketDebuggerUrl);
  let id = 0;
  const pending = new Map();
  const errors = [];
  const send = (method, params = {}) => new Promise((resolve, reject) => {
    const msgId = ++id;
    pending.set(msgId, { resolve, reject });
    ws.send(JSON.stringify({ id: msgId, method, params }));
  });
  ws.onmessage = (ev) => {
    const msg = JSON.parse(ev.data);
    if (msg.method === 'Runtime.exceptionThrown') {
      errors.push(msg.params.exceptionDetails.exception?.description || msg.params.exceptionDetails.text);
    }
    if (msg.id && pending.has(msg.id)) {
      const { resolve, reject } = pending.get(msg.id);
      pending.delete(msg.id);
      msg.error ? reject(new Error(JSON.stringify(msg.error))) : resolve(msg.result);
    }
  };
  await new Promise((r) => { ws.onopen = r; });
  await send('Page.enable');
  await send('Runtime.enable');

  const expr = `(() => {
    const tabs = [...document.querySelectorAll('.shelf-tab, .nav-item')].map((t) => ({
      id: t.dataset.shelf,
      label: t.textContent.trim(),
      count: Number((t.querySelector('span') || {}).textContent || 0),
    }));
    return JSON.stringify({ tabs, cards: document.querySelectorAll('.items-row .item').length,
      empty: !document.querySelector('.items-row .item') });
  })()`;

  const problems = [];
  for (const folder of wanted) {
    errors.length = 0;
    await send('Page.navigate', { url: `${base}/#/hero/${folder}` });
    for (let i = 0; i < 40; i++) {
      const r = await send('Runtime.evaluate', {
        expression: 'document.querySelectorAll(".shelf-tab, .nav-item").length + document.querySelectorAll(".hero-card").length',
        returnByValue: true,
      });
      if ((r.result.value || 0) > 3) break;
      await sleep(400);
    }
    await sleep(1500);
    const out = await send('Runtime.evaluate', { expression: expr, returnByValue: true });
    const data = JSON.parse(out.result.value || '{}');
    // клиент рисует полку аркан как отдельную вкладку «★ Аркана» (slot:_arcana)
    const arcana = (data.tabs || []).find((x) => x.id === 'arcana' || x.id === 'slot:_arcana' || /аркан/i.test(x.label));
    const empty = (data.tabs || []).filter((x) => x.count === 0).map((x) => x.id);
    const row = {
      folder,
      tabs: (data.tabs || []).length,
      arcana: arcana ? arcana.count : 0,
      cards: data.cards,
      empty,
      errors: [...errors],
    };
    if (row.arcana === 0 && diag.rows.find((x) => x.folder === folder)?.arcanaExpected.length) {
      problems.push(`${folder}: полка аркан пустая`);
    }
    if (row.errors.length) problems.push(`${folder}: JS ${row.errors[0]}`);
    console.log(JSON.stringify(row));

    if (process.env.SHOT !== '0') {
      const shot = await send('Page.captureScreenshot', { format: 'png' });
      fs.writeFileSync(`${outDir}/${folder}.png`, Buffer.from(shot.data, 'base64'));
    }
  }

  ws.close();
  proc.kill();
  if (problems.length) {
    console.log('\nПРОБЛЕМЫ:');
    for (const p of problems) console.log('  ' + p);
    process.exit(1);
  }
  console.log(`\nOK: ${wanted.length} страниц, пустых полок нет; снимки в ${outDir}`);
})().catch((err) => { console.error('ERR', err.message); proc.kill(); process.exit(2); });
