// Функциональные сценарии ICDK в headless Edge: клики по карточкам, личностям,
// арканам, «Снять всё», миру. Проверяет не «как выглядит», а «работает ли».
// Запуск: node tools/flows.js
const fs = require('node:fs');
const { spawn } = require('node:child_process');

const base = process.env.BASE || 'http://127.0.0.1:17890';
const port = 9339;
const edge = 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe';
const outDir = 'scratch/shots/flows';
fs.mkdirSync(outDir, { recursive: true });
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

const proc = spawn(edge, ['--headless=new', '--disable-gpu', `--remote-debugging-port=${port}`,
  '--window-size=1500,1032', '--hide-scrollbars', 'about:blank'], { stdio: 'ignore' });

(async () => {
  let page;
  for (let i = 0; i < 60 && !page; i++) {
    try {
      page = (await (await fetch(`http://127.0.0.1:${port}/json/list`)).json()).find((t) => t.type === 'page');
    } catch { /* ждём */ }
    if (!page) await sleep(300);
  }
  if (!page) throw new Error('CDP не поднялся');

  const ws = new WebSocket(page.webSocketDebuggerUrl);
  let id = 0;
  const pending = new Map();
  let jsErrors = [];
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
    if (msg.id && pending.has(msg.id)) {
      const { resolve, reject } = pending.get(msg.id);
      pending.delete(msg.id);
      msg.error ? reject(new Error(JSON.stringify(msg.error))) : resolve(msg.result);
    }
  };
  await new Promise((r) => { ws.onopen = r; });
  await send('Page.enable');
  await send('Runtime.enable');

  const ev = async (expression) => {
    const out = await send('Runtime.evaluate', { expression, returnByValue: true, awaitPromise: true });
    return out.result.value;
  };
  const goto = async (url, wait = 2600) => {
    jsErrors = [];
    await send('Page.navigate', { url });
    await sleep(wait);
  };

  const results = [];
  const check = async (name, fn) => {
    let error = null;
    try {
      error = await fn();
    } catch (err) {
      error = err.message;
    }
    if (jsErrors.length && !error) error = 'JS: ' + jsErrors[0].split('\n')[0];
    if (error) {
      const shot = await send('Page.captureScreenshot', { format: 'png' });
      const file = `${outDir}/${name}.png`;
      fs.writeFileSync(file, Buffer.from(shot.data, 'base64'));
      results.push({ name, ok: false, error, shot: file });
      console.log(`FAIL ${name}: ${error}`);
    } else {
      results.push({ name, ok: true });
      console.log(`ok   ${name}`);
    }
  };

  // 1. Сетка героев → страница героя
  await goto(`${base}/#/`, 3200);
  await check('grid → hero page', async () => {
    const before = await ev('location.hash');
    await ev(`document.querySelector('.hero-card')?.click()`);
    await sleep(1800);
    const after = await ev('location.hash');
    const name = await ev(`document.querySelector('#skinname')?.textContent || ''`);
    if (before === after) return 'маршрут не сменился';
    if (!name) return 'на странице героя нет имени';
    return null;
  });

  // 2. Аркана: надеть → снять всё → надеть снова
  const resetHero = async (folder) => {
    await ev(`fetch('/api/loadout',{method:'POST',headers:{'content-type':'application/json'},body:JSON.stringify({folder:${JSON.stringify(folder)},picks:[]})})`);
    await sleep(700);
  };

  // Разделы героя с 5 декабря — вертикальный рейс .nav-item, а не лента .shelf-tab.
  // Ищем по обоим, чтобы сценарий не врал «нет вкладки», когда разметку поменяли.
  const clickShelf = (pattern) => ev(`(() => {
    const re = new RegExp(${JSON.stringify(pattern)}, 'i');
    const t = [...document.querySelectorAll('.nav-item, .shelf-tab')].find((x) => re.test(x.textContent));
    if (!t) return false;
    t.click();
    return true;
  })()`);

  const arcana = async (hero) => {
    await goto(`${base}/#/hero/${hero}`, 3200);
    await resetHero(hero);
    await check(`${hero}: аркана надевается`, async () => {
      const ok = await clickShelf('аркан');
      if (!ok) return 'нет вкладки аркан';
      await sleep(700);
      await ev(`document.querySelector('.items-row .item')?.click()`);
      await sleep(900);
      const equipped = await ev(`document.querySelectorAll('.equipped-strip > *').length`);
      const badge = await ev(`document.querySelectorAll('.items-row .item.sel').length`);
      if (!equipped && !badge) return 'карточка не выбралась (нет «Надето»)';
      return null;
    });
    await check(`${hero}: «Снять всё» очищает`, async () => {
      await ev(`document.querySelector('#clear')?.click()`);
      await sleep(2600);
      // базовая строка «стоковый образ» остаётся всегда — считаем только надетые вещи
      const equipped = await ev(`document.querySelectorAll('.equipped-strip .strip-item').length`);
      const picks = await ev(`fetch('/api/hero?folder=${hero}').then(r=>r.json()).then(d=>Object.keys(d.picks||{}).length)`);
      if (equipped !== 0) return `после снятия осталось ${equipped}`;
      if (picks !== 0) return `на сервере остались picks: ${picks}`;
      return null;
    });
  };
  await arcana('nevermore');
  await arcana('drow_ranger');

  // 3. Личность
  await goto(`${base}/#/hero/invoker`, 3200);
  await check('invoker: переключение личности', async () => {
    const before = await ev(`document.querySelector('#skinslot')?.textContent || ''`);
    const clicked = await ev(`(() => { const t=[...document.querySelectorAll('[data-persona-tab]')].find(x=>Number(x.dataset.personaTab)>0); if(!t) return false; t.click(); return true; })()`);
    if (!clicked) return 'нет вкладки личности';
    await sleep(1200);
    const after = await ev(`document.querySelector('#skinslot')?.textContent || ''`);
    if (!/ЛИЧНОСТЬ/i.test(after)) return `подзаголовок не сменился: "${before}" → "${after}"`;
    return null;
  });

  // 3b. Поиск героя и снятие через «×» в полосе
  await goto(`${base}/#/`, 3000);
  await check('поиск героя фильтрует сетку', async () => {
    const ok = await ev(`(() => { const q=document.querySelector('#q'); if(!q) return false; q.value='axe'; q.dispatchEvent(new Event('input',{bubbles:true})); return true; })()`);
    if (!ok) return 'нет поля поиска';
    await sleep(600);
    const cards = await ev(`document.querySelectorAll('.hero-card').length`);
    if (cards === 0) return 'после поиска пусто';
    if (cards > 20) return `фильтр не сработал: ${cards} карточек`;
    return null;
  });

  await goto(`${base}/#/hero/drow_ranger`, 3200);
  await resetHero('drow_ranger');
  await check('крестик в «Надето» снимает вещь', async () => {
    const ok = await clickShelf('аркан');
    if (!ok) return 'нет вкладки аркан';
    await sleep(700);
    await ev(`document.querySelector('.items-row .item')?.click()`);
    await sleep(1200);
    const before = await ev(`document.querySelectorAll('.equipped-strip .strip-item').length`);
    if (!before) return 'нечего снимать (карточка не выбралась)';
    await ev(`document.querySelector('.equipped-strip .strip-item')?.click()`);
    await sleep(1600);
    const after = await ev(`document.querySelectorAll('.equipped-strip .strip-item').length`);
    if (after >= before) return `после крестика осталось ${after} из ${before}`;
    return null;
  });

  // 3c. Пресет: собрать → сохранить → снять → загрузить
  await goto(`${base}/#/hero/drow_ranger`, 3200);
  await resetHero('drow_ranger');
  await check('пресет: сохранить → снять → загрузить', async () => {
    await clickShelf('аркан');
    await sleep(700);
    await ev(`document.querySelector('.items-row .item')?.click()`);
    await sleep(1200);
    const picked = await ev(`document.querySelectorAll('.equipped-strip .strip-item').length`);
    if (!picked) return 'нечего сохранять (карточка не выбралась)';

    await ev(`window.prompt = () => 'auto-test'; document.querySelector('#btn-preset-save')?.click()`);
    await sleep(2000);
    await ev(`document.querySelector('#clear')?.click()`);
    await sleep(2500);
    if (await ev(`document.querySelectorAll('.equipped-strip .strip-item').length`)) return 'снятие не сработало';

    const applied = await ev(`(() => {
      const sel = document.querySelector('#presets');
      if (!sel) return false;
      const opt = [...sel.options].find((o) => /auto-test/i.test(o.textContent) || /auto-test/i.test(o.value));
      if (!opt) return false;
      sel.value = opt.value;
      sel.dispatchEvent(new Event('change', { bubbles: true }));
      document.querySelector('#btn-preset-apply')?.click();
      return true;
    })()`);
    if (!applied) return 'пресет не появился в списке';
    await sleep(3000);
    const restored = await ev(`document.querySelectorAll('.equipped-strip .strip-item').length`);
    if (!restored) return 'после загрузки пресета пусто';
    return null;
  });

  // 4. Мир: выбор и снятие (и прокрутка не прыгает наверх)
  await goto(`${base}/#/world`, 3200);
  await check('world: выбор карточки', async () => {
    // Прокручиваем середину списка: именно оттуда клик раньше откидывал наверх.
    const scrolled = await ev(`(() => { const s=document.querySelector('.world-scroll'); if(!s) return -1; s.scrollTop = 900; return s.scrollTop; })()`);
    if (scrolled <= 0) return `прокрутки нет (${scrolled})`;
    const clicked = await ev(`(() => {
      const s = document.querySelector('.world-scroll');
      const cards = [...s.querySelectorAll('.world-card')].filter((c) => !c.classList.contains('reset') && !c.classList.contains('on'));
      const c = cards[Math.min(6, cards.length - 1)];
      if (!c) return null;
      c.click();
      return c.dataset.kind + '|' + (c.dataset.id || '');
    })()`);
    if (!clicked) return 'нет карточек мира';
    await sleep(1400);
    const after = await ev(`document.querySelector('.world-scroll')?.scrollTop ?? -1`);
    if (after < scrolled * 0.5) return `прокрутка сбросилась: ${scrolled} → ${after}`;
    const on = await ev(`document.querySelectorAll('.world-card.on').length`);
    if (!on) return 'выбор не подсветился';
    const [kind] = clicked.split('|');
    const marked = await ev(`document.querySelectorAll('.world-card.on[data-kind="${kind}"]').length`);
    if (marked !== 1) return `в секции ${kind} подсвечено ${marked} карточек`;
    return null;
  });

  ws.close();
  proc.kill();
  const failed = results.filter((r) => !r.ok);
  fs.writeFileSync('scratch/flows.json', JSON.stringify(results, null, 1));
  console.log(`\nсценариев: ${results.length}, провалено: ${failed.length}`);
  process.exit(failed.length ? 1 : 0);
})().catch((err) => { console.error('ERR', err.message); proc.kill(); process.exit(2); });
