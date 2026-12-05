// Узкие окна: раскладка не должна выезжать по горизонтали и не должна терять
// шапку. Проверяем ширины от 1080 (MinimumSize окна) до 1500 на сетке и странице героя.
// Запуск: node tools/narrow.js  (BASE=…, нужен работающий сервер)
const base = process.env.BASE || 'http://127.0.0.1:17890';
const port = 9344;
const edge = 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe';
const { spawn } = require('node:child_process');
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const proc = spawn(edge, ['--headless=new', '--disable-gpu', `--remote-debugging-port=${port}`,
  '--window-size=1500,900', '--hide-scrollbars', 'about:blank'], { stdio: 'ignore' });

(async () => {
  let page;
  for (let i = 0; i < 60 && !page; i++) {
    try { page = (await (await fetch(`http://127.0.0.1:${port}/json/list`)).json()).find((t) => t.type === 'page'); } catch {}
    if (!page) await sleep(300);
  }
  if (!page) throw new Error('CDP не поднялся');
  const ws = new WebSocket(page.webSocketDebuggerUrl);
  let id = 0; const pending = new Map();
  const send = (m, p = {}) => new Promise((res, rej) => {
    const i = ++id; pending.set(i, { res, rej });
    ws.send(JSON.stringify({ id: i, method: m, params: p }));
  });
  ws.onmessage = (ev) => {
    const m = JSON.parse(ev.data);
    if (m.id && pending.has(m.id)) {
      const { res, rej } = pending.get(m.id); pending.delete(m.id);
      m.error ? rej(new Error(JSON.stringify(m.error))) : res(m.result);
    }
  };
  await new Promise((r) => { ws.onopen = r; });
  await send('Page.enable'); await send('Runtime.enable');
  const ev = async (e) => (await send('Runtime.evaluate', { expression: e, returnByValue: true, awaitPromise: true })).result.value;

  // 1080x680 — MinimumSize окна лаунчера; ниже 1080 пользователь окно не ужмёт,
  // поэтому 620/380 из медиазапросов в приложении недостижимы и здесь не проверяются.
  const widths = [1500, 1200, 1080];
  const pages = ['#/', '#/hero/nevermore', '#/world'];
  let bad = 0;
  for (const hash of pages) {
    await send('Page.navigate', { url: `${base}/${hash}` });
    await sleep(3200);
    for (const w of widths) {
      await send('Emulation.setDeviceMetricsOverride', { width: w, height: 900, deviceScaleFactor: 1, mobile: false });
      await sleep(700);
      const r = await ev(`(() => {
        const de = document.documentElement;
        const top = document.querySelector('.topbar');
        const actions = document.querySelector('.top-actions');
        const first = actions && actions.querySelector('.btn');
        const fr = first && first.getBoundingClientRect();
        return JSON.stringify({
          over: de.scrollWidth > de.clientWidth + 1,
          scroll: de.scrollWidth, client: de.clientWidth,
          topbar: top ? Math.round(top.getBoundingClientRect().height) : -1,
          btnFits: fr ? fr.right <= de.clientWidth + 1 : null
        });
      })()`);
      const o = JSON.parse(r);
      const ok = !o.over && o.topbar > 0 && o.btnFits !== false;
      if (!ok) bad++;
      console.log(`${ok ? 'OK  ' : 'FAIL'} ${w}px ${hash.padEnd(18)} scroll=${o.scroll} client=${o.client} topbar=${o.topbar} btnFits=${o.btnFits}`);
    }
    await send('Emulation.clearDeviceMetricsOverride');
  }
  ws.close(); proc.kill();
  console.log(bad ? `провалов: ${bad}` : 'все ширины чистые');
  process.exit(bad ? 1 : 0);
})().catch((e) => { console.error('ERR', e.message); proc.kill(); process.exit(2); });
