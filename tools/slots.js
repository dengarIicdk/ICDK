// Доп. слоты: выбор вещи из раздела обязан занимать свой квадрат на кукле и полосу «Надето».
const { spawn } = require('node:child_process');
const port = 9347, sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const proc = spawn('C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe', ['--headless=new', '--disable-gpu', `--remote-debugging-port=${port}`, '--window-size=1500,1032', 'about:blank'], { stdio: 'ignore' });
(async () => {
  let page; for (let i = 0; i < 60 && !page; i++) { try { page = (await (await fetch(`http://127.0.0.1:${port}/json/list`)).json()).find((t) => t.type === 'page'); } catch {} if (!page) await sleep(300); }
  const ws = new WebSocket(page.webSocketDebuggerUrl); let id = 0; const p = new Map();
  const send = (m, params = {}) => new Promise((res, rej) => { const i = ++id; p.set(i, { res, rej }); ws.send(JSON.stringify({ id: i, method: m, params })); });
  ws.onmessage = (e) => { const m = JSON.parse(e.data); if (m.id && p.has(m.id)) { const { res, rej } = p.get(m.id); p.delete(m.id); m.error ? rej(new Error(JSON.stringify(m.error))) : res(m.result); } };
  await new Promise((r) => (ws.onopen = r)); await send('Page.enable'); await send('Runtime.enable');
  const ev = async (x) => (await send('Runtime.evaluate', { expression: x, returnByValue: true, awaitPromise: true })).result.value;

  const base = 'http://127.0.0.1:17890';
  const cases = [
    ['centaur', 'slot:costume', ['costume']],
    ['centaur', 'slot:pet', ['pet', 'summon']],
    ['centaur', 'slot:taunt', ['taunt']],
    ['nevermore', 'slot:taunt', ['taunt']],
    ['axe', 'slot:taunt', ['taunt']],
  ];
  let fails = 0;
  for (const [hero, shelf, cellSlots] of cases) {
    await ev(`fetch('/api/loadout',{method:'POST',headers:{'content-type':'application/json'},body:JSON.stringify({folder:${JSON.stringify(hero)},picks:[]})})`);
    await sleep(400);
    await send('Page.navigate', { url: `${base}/?t=${Date.now()}#/hero/${hero}` });
    await sleep(5200);
    const has = await ev(`(() => { const b = document.querySelector('.shelf-tab[data-shelf="${shelf}"]'); if (!b) return false; b.click(); return true; })()`);
    if (!has) {
      console.log('FAIL', hero, shelf, 'нет вкладки; tabs:', JSON.stringify(await ev(`[...document.querySelectorAll('.shelf-tab')].map((t) => t.dataset.shelf)`)));
      fails++;
      continue;
    }
    await sleep(900);
    const clicked = await ev(`(() => { const i = document.querySelector('.items-row .item'); if (!i) return null; i.click(); return i.dataset.item; })()`);
    await sleep(2400);
    const strip = await ev(`document.querySelectorAll('.equipped-strip .strip-item').length`);
    const cell = await ev(`(() => { const list = ${JSON.stringify(cellSlots)}; const c = [...document.querySelectorAll('.hslot')].find((x) => list.includes(x.dataset.slot)); return c ? c.classList.contains('picked') : 'no-cell'; })()`);
    const ok = Boolean(clicked) && strip >= 1 && cell === true;
    if (!ok) fails++;
    console.log(ok ? 'ok ' : 'FAIL', hero, shelf, 'item=' + clicked, 'strip=' + strip, 'cell=' + cell);
  }
  console.log('провалено:', fails);
  ws.close(); proc.kill(); process.exit(fails ? 1 : 0);
})().catch((e) => { console.error(e.message); proc.kill(); process.exit(1); });
