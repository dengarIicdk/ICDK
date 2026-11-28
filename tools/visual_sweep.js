// Визуальный прогон с локальной vision-моделью (LM Studio): скриншот страницы →
// вопрос про конкретные дефекты → текстовый вердикт. Без квот, всё локально.
// Запуск: node tools/visual_sweep.js [--limit=N] [--tab=arcana|persona]
const fs = require('node:fs');
const { spawn } = require('node:child_process');

const base = process.env.BASE || 'http://127.0.0.1:17890';
const lmUrl = process.env.LMSTUDIO_URL || 'http://127.0.0.1:1234/v1';
const model = process.env.LMSTUDIO_MODEL || 'qwen3-vl-8b-instruct';
const port = 9338;
const edge = 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe';
const outDir = 'scratch/shots/sweep';
fs.mkdirSync(outDir, { recursive: true });
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

const argLimit = Number((process.argv.find((a) => a.startsWith('--limit=')) || '').split('=')[1] || 0);

const personaHeroes = ['antimage', 'axe', 'bristleback', 'crystal_maiden', 'dragon_knight', 'invoker',
  'legion_commander', 'mirana', 'morphling', 'oracle', 'phantom_assassin', 'pudge'];
const arcanaHeroes = ['legion_commander', 'terrorblade', 'nevermore', 'pudge', 'monkey_king', 'juggernaut',
  'earthshaker', 'ogre_magi', 'windrunner', 'drow_ranger', 'tidehunter'];
const extra = ['wisp', 'kez', 'largo', 'medusa', 'rubick'];

async function ask(file) {
  const b64 = fs.readFileSync(file).toString('base64');
  const res = await fetch(lmUrl + '/chat/completions', {
    method: 'POST',
    headers: { 'content-type': 'application/json' },
    body: JSON.stringify({
      model,
      temperature: 0.1,
      max_tokens: 300,
      messages: [{
        role: 'user',
        content: [
          { type: 'text', text: 'Скриншот приложения ICDK. Ищи ТОЛЬКО серьёзные дефекты: (1) пустые/битые картинки вместо арта, (2) текст, который реально обрезан или налезает на другой текст, (3) кнопка или элемент вылез за окно либо перекрыл другой элемент. НЕ считай дефектами: обрезку арта внутри карточки (object-fit cover), всплывающие уведомления (toast) и длинные подписи с многоточием. Если серьёзных дефектов нет — ответь ровно "ок". Иначе одна строка на дефект: "где: что".' },
          { type: 'image_url', image_url: { url: 'data:image/png;base64,' + b64 } },
        ],
      }],
    }),
  });
  const data = await res.json();
  if (data.error) throw new Error(data.error.message || JSON.stringify(data.error));
  return (data.choices?.[0]?.message?.content || '').trim();
}

(async () => {
  const proc = spawn(edge, ['--headless=new', '--disable-gpu', `--remote-debugging-port=${port}`,
    '--window-size=1500,1032', '--hide-scrollbars', 'about:blank'], { stdio: 'ignore' });
  const list = await (async () => {
    for (let i = 0; i < 60; i++) {
      try {
        const pages = await (await fetch(`http://127.0.0.1:${port}/json/list`)).json();
        const page = pages.find((p) => p.type === 'page');
        if (page) return page;
      } catch { /* ждём */ }
      await sleep(300);
    }
    throw new Error('CDP не поднялся');
  })();

  const ws = new WebSocket(list.webSocketDebuggerUrl);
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

  const pages = [
    { url: `${base}/#/`, name: 'grid-heroes' },
    { url: `${base}/#/world`, name: 'grid-world' },
    ...[...new Set([...arcanaHeroes, ...personaHeroes, ...extra])].map((h) => ({ url: `${base}/#/hero/${h}`, name: 'hero-' + h })),
  ];
  const target = argLimit ? pages.slice(0, argLimit) : pages;
  const results = [];

  for (const page of target) {
    await send('Page.navigate', { url: page.url });
    await sleep(4600);
    await send('Runtime.evaluate', { expression: 'document.querySelectorAll(".toast").forEach((t) => t.remove())' });
    // для героев открываем вкладку аркан, если она есть
    await send('Runtime.evaluate', {
      expression: `(() => { const t=[...document.querySelectorAll('.shelf-tab')].find(x=>/аркан/i.test(x.textContent)); t?.click(); return !!t; })()`,
      returnByValue: true,
    });
    await sleep(800);
    const shot = await send('Page.captureScreenshot', { format: 'png' });
    const file = `${outDir}/${page.name}.png`;
    fs.writeFileSync(file, Buffer.from(shot.data, 'base64'));
    let verdict;
    try {
      verdict = await ask(file);
    } catch (err) {
      verdict = 'vision: ' + err.message;
    }
    const ok = /^ок[.!]?$/i.test(verdict.trim()) || /отсутствуют|дефектов нет|всё ок|все ок/i.test(verdict);
    results.push({ page: page.name, ok, verdict });
    console.log(`${ok ? 'OK ' : 'BUG'} ${page.name}: ${verdict.replace(/\n+/g, ' | ').slice(0, 300)}`);
  }

  ws.close();
  proc.kill();
  fs.writeFileSync('scratch/visual_sweep.json', JSON.stringify(results, null, 1));
  const bugs = results.filter((r) => !r.ok && !r.verdict.startsWith('vision:'));
  console.log(`\nстраниц: ${results.length}, с замечаниями: ${bugs.length}`);
  process.exit(0);
})().catch((err) => { console.error('ERR', err.message); process.exit(2); });
