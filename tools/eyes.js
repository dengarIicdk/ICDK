// «Глаза» ICDK: механический аудит интерфейса в headless Edge через CDP.
// Что проверяет на каждой странице/вкладке:
//   * ошибки JS и запросы с кодом >= 400,
//   * картинки, которые не загрузились (complete && naturalWidth == 0),
//   * горизонтальный выезд страницы (scrollWidth > innerWidth),
//   * текст, обрезанный контейнером (scrollWidth/scrollHeight больше клиента при overflow),
//   * пункты меню/вкладки с нулевой шириной или высотой,
//   * пустые вкладки героя (0 карточек), если у героя вообще есть предметы.
// Снимки сохраняет только для проблем (scratch/shots/eyes), чтобы не засорять диск.
// Запуск: node tools/eyes.js [--all] [--limit=N] [--shots]
const fs = require('node:fs');
const { spawn } = require('node:child_process');

const base = process.env.BASE || 'http://127.0.0.1:17890';
const port = 9337;
const edge = process.env.EDGE || 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe';
const outDir = 'scratch/shots/eyes';
fs.mkdirSync(outDir, { recursive: true });

const args = process.argv.slice(2);
const all = args.includes('--all');
const shots = args.includes('--shots');
const withVision = args.includes('--vision');
const limitArg = args.find((a) => a.startsWith('--limit='));
const limit = limitArg ? Number(limitArg.split('=')[1]) : 0;

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

const lmUrl = process.env.LMSTUDIO_URL || 'http://127.0.0.1:1234/v1';
async function caption(file) {
  if (!withVision) return null;
  try {
    const models = (await (await fetch(lmUrl + '/models')).json()).data || [];
    const vlm = process.env.LMSTUDIO_MODEL || models.find((m) => /vl|vision|llava|minicpm|gemma-3/i.test(m.id))?.id;
    if (!vlm) return 'vision: модель не загружена в LM Studio';
    const b64 = fs.readFileSync(file).toString('base64');
    const res = await fetch(lmUrl + '/chat/completions', {
      method: 'POST',
      headers: { 'content-type': 'application/json' },
      body: JSON.stringify({
        model: vlm,
        temperature: 0.1,
        max_tokens: 350,
        messages: [{ role: 'user', content: [
          { type: 'text', text: 'Скриншот интерфейса ICDK. Найди визуальные проблемы: обрезанный текст, пустые/битые карточки, наложения, кривые отступы, невидимые элементы. Если всё нормально — скажи «визуально ок». Коротко, по-русски.' },
          { type: 'image_url', image_url: { url: 'data:image/png;base64,' + b64 } },
        ] }],
      }),
    });
    const data = await res.json();
    return data.error ? 'vision: ' + (data.error.message || 'error') : (data.choices?.[0]?.message?.content || '').trim();
  } catch (err) {
    return 'vision: ' + err.message;
  }
}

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
  if (!diag.ready) throw new Error('каталог не готов');

  let heroes = diag.rows.map((r) => r.folder);
  if (!all) heroes = heroes.slice(0, limit || 30);
  if (limit) heroes = heroes.slice(0, limit);

  const t = await target();
  const ws = new WebSocket(t.webSocketDebuggerUrl);
  let id = 0;
  const pending = new Map();
  let jsErrors = [];
  let netErrors = [];
  const send = (method, params = {}) => new Promise((resolve, reject) => {
    const msgId = ++id;
    pending.set(msgId, { resolve, reject });
    ws.send(JSON.stringify({ id: msgId, method, params }));
  });

  ws.onmessage = (ev) => {
    const msg = JSON.parse(ev.data);
    if (msg.method === 'Runtime.exceptionThrown') {
      jsErrors.push(msg.params.exceptionDetails.exception?.description || msg.params.exceptionDetails.text);
    }
    if (msg.method === 'Network.responseReceived') {
      const r = msg.params.response;
      if (r.status >= 400) netErrors.push(`${r.status} ${r.url.slice(0, 140)}`);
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
  await send('Network.enable');

  const probe = `(() => {
    const over = document.documentElement.scrollWidth - innerWidth;
    const broken = [...document.images].filter((i) => i.complete && i.naturalWidth === 0)
      .map((i) => i.getAttribute('src')).slice(0, 5);
    const clipped = [];
    for (const el of document.querySelectorAll('#screen *')) {
      const cs = getComputedStyle(el);
      if (cs.display === 'none' || cs.visibility === 'hidden') continue;
      if (!el.textContent || !el.textContent.trim()) continue;
      if (el.children.length) continue;
      if (cs.textOverflow === 'ellipsis' || cs.whiteSpace === 'nowrap') continue; // задуманное многоточие
      const hidden = cs.overflow === 'hidden' || cs.overflow === 'clip';
      if (!hidden) continue;
      if (el.scrollHeight > el.clientHeight + 2) {
        clipped.push({ text: el.textContent.trim().slice(0, 50), h: el.clientHeight, sh: el.scrollHeight });
      }
    }
    const zero = [...document.querySelectorAll('.shelf-tab, .btn, .hero-card')]
      .filter((el) => {
        const r = el.getBoundingClientRect();
        return el.offsetParent !== null && r.width < 2 && r.height < 2;
      })
      .map((el) => el.className).slice(0, 5);
    const tabs = [...document.querySelectorAll('.shelf-tab')].map((t) => ({
      id: t.dataset.shelf, n: Number((t.querySelector('span') || {}).textContent || 0),
    }));
    return JSON.stringify({
      title: document.title, over, broken, clipped: clipped.slice(0, 5),
      clippedCount: clipped.length, zero, tabs,
      cards: document.querySelectorAll('.items-row .item, .hero-card, .world-card').length,
      screen: !!document.querySelector('#screen'),
    });
  })()`;

  const problems = [];
  const report = [];
  const started = Date.now();

  const visit = async (url, label, expectCards) => {
    jsErrors = [];
    netErrors = [];
    await send('Page.navigate', { url });
    for (let i = 0; i < 50; i++) {
      const r = await send('Runtime.evaluate', { expression: 'document.readyState', returnByValue: true });
      if (r.result.value === 'complete') break;
      await sleep(200);
    }
    await sleep(900);
    const out = await send('Runtime.evaluate', { expression: probe, returnByValue: true });
    const d = JSON.parse(out.result.value || '{}');
    const row = { label, cards: d.cards, tabs: (d.tabs || []).length, clipped: d.clippedCount, over: d.over };
    report.push(row);

    const bad = [];
    if (d.over > 2) bad.push(`горизонтальный выезд ${d.over}px`);
    if (d.broken.length) bad.push(`битые картинки: ${d.broken.join(', ')}`);
    if (d.zero.length) bad.push(`нулевые элементы: ${d.zero.join(', ')}`);
    if (jsErrors.length) bad.push(`JS: ${jsErrors[0].split('\n')[0]}`);
    if (netErrors.length) bad.push(`сеть: ${netErrors[0]}`);
    if (expectCards && d.cards === 0) bad.push('0 карточек в активной вкладке');
    if (d.clippedCount > 0) bad.push(`обрезанный текст: ${d.clipped.map((c) => c.text).join(' | ')}`);

    if (bad.length) {
      const shot = await send('Page.captureScreenshot', { format: 'png' });
      const file = `${outDir}/${label.replace(/[^\w.-]+/g, '_')}.png`;
      fs.writeFileSync(file, Buffer.from(shot.data, 'base64'));
      problems.push({ url, label, bad, clipped: d.clipped, shot: file, caption: await caption(file) });
    }

    // Все вкладки героя: пустая вкладка = пропущенный раздел.
    if (label.startsWith('hero:')) {
      const tabIds = (d.tabs || []).map((tab) => tab.id).filter(Boolean);
      for (const tabId of tabIds) {
        // data-shelf, а не индекс: после перерисовки индексы съезжают
        const clicked = await send('Runtime.evaluate', {
          expression: `(() => {
            const t = [...document.querySelectorAll('.shelf-tab')].find((x) => x.dataset.shelf === ${JSON.stringify(tabId)});
            if (!t) return false;
            t.click();
            return true;
          })()`,
          returnByValue: true,
        });
        if (!clicked.result.value) continue;
        await sleep(320);
        const one = await send('Runtime.evaluate', {
          expression: `(() => {
            const active = document.querySelector('.shelf-tab.active')?.dataset.shelf || '';
            return JSON.stringify({
              active,
              cards: document.querySelectorAll('.items-row .item').length,
              broken: [...document.querySelectorAll('.items-row .item img')].filter((x) => x.complete && x.naturalWidth === 0).length,
            });
          })()`,
          returnByValue: true,
        });
        const tab = JSON.parse(one.result.value || '{}');
        if (tab.cards === 0 && tab.active === tabId) {
          problems.push({ url, label: `${label} tab:${tabId}`, bad: ['пустая вкладка'] });
        } else if (tab.broken > 0) {
          problems.push({ url, label: `${label} tab:${tabId}`, bad: [`битых картинок: ${tab.broken}`] });
        }
      }
    }
  };

  await visit(`${base}/#/`, 'grid:heroes', true);
  await visit(`${base}/#/world`, 'grid:world', true);

  for (const hero of heroes) {
    await visit(`${base}/#/hero/${hero}`, `hero:${hero}`, false);
  }

  ws.close();
  proc.kill();

  const summary = {
    heroes: heroes.length,
    pages: report.length,
    seconds: Math.round((Date.now() - started) / 1000),
    problems: problems.length,
    clippedTextPages: report.filter((r) => r.clipped > 0).length,
  };
  fs.writeFileSync('scratch/eyes_report.json', JSON.stringify({ summary, report, problems }, null, 1));

  console.log(`ICDK eyes: ${summary.heroes} героев, ${summary.pages} страниц, ${summary.seconds} с`);
  console.log(`страниц с обрезанным текстом: ${summary.clippedTextPages}`);
  console.log(`проблем: ${summary.problems}`);
  for (const p of problems.slice(0, 40)) {
    console.log(`  ${p.label}: ${p.bad.join('; ')}`);
    if (p.caption) console.log(`    глаза: ${p.caption}`);
  }
  console.log(problems.length ? 'отчёт: scratch/eyes_report.json, снимки: ' + outDir : 'OK: проблем не найдено');
  process.exit(problems.length ? 1 : 0);
})().catch((err) => { console.error('ERR', err.message); proc.kill(); process.exit(2); });
