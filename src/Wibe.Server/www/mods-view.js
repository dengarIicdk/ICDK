/* Раздел «Моды» внутри приложения: каталог с загрузкой и своя библиотека паков.
   Функционал взят у Dota 2 Mod Manager, оформление — родное, из style.css.
   Файл подключается перед app.js: он только объявляет функции, а зовёт их route(). */

const MODS = {
  loaded: false,
  sub: 'catalog',        // catalog | library
  cat: 'all',
  q: '',
  shown: 60,
  catalog: { ok: true, mods: [], categories: [], total: 0 },
  library: { mods: [], master: true, folder: '' },
  poll: 0,
};

function setModsSub(sub) {
  MODS.sub = sub;
}

async function loadModsCatalog(refresh) {
  const q = encodeURIComponent(MODS.q.trim());
  const cat = encodeURIComponent(MODS.cat);
  try {
    const data = await api.get(`/api/catalog?refresh=${refresh ? 1 : 0}&q=${q}&cat=${cat}`);
    if (data.ok) {
      MODS.catalog = data;
    } else {
      MODS.catalog = { ok: false, mods: [], categories: MODS.catalog.categories, total: 0, message: data.message };
    }
  } catch (err) {
    MODS.catalog = { ok: false, mods: [], categories: [], total: 0, message: 'каталог недоступен: ' + err.message };
  }
}

async function loadModsLibrary() {
  try {
    const data = await api.get('/api/library');
    if (data.ok) MODS.library = data;
  } catch (err) {
    /* библиотека не ответила — покажем то, что уже было */
  }
}

async function renderMods() {
  const screen = $('#screen');
  if (!screen) return;

  if (!MODS.loaded) {
    screen.innerHTML = html`<div class="heroes-screen"><div class="heroes-toolbar">
      <span class="hint">загружаю каталог модов…</span></div></div>`;
    await Promise.all([loadModsCatalog(false), loadModsLibrary()]);
    MODS.loaded = true;
  }

  const cat = MODS.catalog;
  const lib = MODS.library;
  const isLib = MODS.sub === 'library';

  const rail = [];
  rail.push(html`<div class="rail-head">библиотека</div>`);
  rail.push(html`<button class="rail-row ${isLib ? 'on' : ''}" data-sub="library">
      <i></i><span>Установленные</span><b>${(lib.mods || []).filter((x) => !x.isSession).length}</b></button>`);
  rail.push(html`<div class="rail-head">категории</div>`);
  rail.push(html`<button class="rail-row ${!isLib && MODS.cat === 'all' ? 'on' : ''}" data-cat="all">
      <i></i><span>Все моды</span><b>${cat.total || ''}</b></button>`);
  for (const category of cat.categories || []) {
    rail.push(html`<button class="rail-row ${!isLib && MODS.cat === category ? 'on' : ''}" data-cat="${esc(category)}">
        <i></i><span>${esc(category)}</span></button>`);
  }

  screen.innerHTML = html`
    <div class="mods-screen">
      <aside class="mods-rail">${rail.join('')}</aside>
      <div class="mods-main">
        <div class="heroes-toolbar">
          <label class="search">
            <span style="color:var(--dim)">⌕</span>
            <input id="modq" placeholder="поиск мода" value="${esc(MODS.q)}" autocomplete="off" />
          </label>
          <span class="hint" id="modcount">${isLib
            ? `${(lib.mods || []).length} пак(ов)`
            : (cat.ok ? `${(cat.mods || []).length} из ${cat.total}` : '')}</span>
          <div class="spacer"></div>
          <label class="mods-master" title="Выключить все моды сразу, чтобы запустить ванильную игру">
            <input type="checkbox" id="modmaster" ${lib.master ? 'checked' : ''} />
            <span>моды включены</span>
          </label>
          <button class="btn quiet" id="modimport" title="Импорт готового мода: .vpk или .zip">импорт</button>
          <button class="btn quiet" id="modfolder" title="Импорт папки с файлами мода">папка</button>
        </div>
        <div id="modbody" style="flex:1;min-height:0;display:flex;flex-direction:column"></div>
        <div class="mods-progress" id="modprogress" hidden>
          <span id="modprogress-label">установка…</span>
          <div class="track"><div class="fill"></div></div>
          <span id="modprogress-size"></span>
        </div>
      </div>
    </div>`;

  for (const row of screen.querySelectorAll('.rail-row')) {
    row.addEventListener('click', () => {
      if (row.dataset.sub === 'library') {
        location.hash = '#/mods/library';
        return;
      }
      MODS.cat = row.dataset.cat || 'all';
      MODS.shown = 60;
      if (MODS.sub !== 'catalog') {
        location.hash = '#/mods';
        return;
      }
      loadModsCatalog(false).then(renderMods);
    });
  }

  const body = $('#modbody');
  if (isLib) {
    paintModsLibrary(body);
  } else {
    paintModsCatalog(body);
  }

  $('#modmaster').addEventListener('change', (e) => modsMaster(e.target.checked));
  $('#modimport').addEventListener('click', () => modsImportFile());
  $('#modfolder').addEventListener('click', () => modsImportFolder());

  const input = $('#modq');
  let timer = 0;
  input.addEventListener('input', () => {
    MODS.q = input.value;
    clearTimeout(timer);
    timer = setTimeout(() => {
      if (MODS.sub !== 'catalog') {
        location.hash = '#/mods';
        return;
      }
      loadModsCatalog(false).then(renderMods);
    }, 350);
  });
}

function paintModsCatalog(body) {
  const cat = MODS.catalog;
  if (!cat.ok) {
    body.innerHTML = html`<div class="lib-empty">${esc(cat.message || 'каталог недоступен')}</div>`;
    return;
  }
  if (!cat.mods.length) {
    body.innerHTML = html`<div class="lib-empty">${MODS.q
      ? `Ничего не нашлось по запросу «${esc(MODS.q)}».`
      : 'В этой категории пока пусто.'}</div>`;
    return;
  }

  const shown = Math.min(MODS.shown, cat.mods.length);
  const cards = cat.mods.slice(0, shown).map((mod) => html`
    <button class="hero-card" data-mod="${esc(mod.key)}" title="${esc(mod.name)}">
      <span class="art-slot">${mod.preview
        ? html`<img loading="lazy" src="${esc(mod.preview)}" alt=""
               onerror="this.onerror=null;this.parentNode.textContent='◇'" />`
        : '◇'}</span>
      ${mod.priority ? html`<span class="hero-badge early">ранний слот</span>` : ''}
      <div class="cap"><b>${esc(mod.name)}</b><span>${esc(mod.category)}</span></div>
    </button>`).join('');

  body.innerHTML = html`
    <div class="heroes-grid" id="modgrid">${cards}</div>
    ${shown < cat.mods.length
      ? `<button class="btn quiet" id="modmore" style="margin:2px 2px 18px;align-self:flex-start">
           Показать ещё (${cat.mods.length - shown})</button>`
      : ''}`;

  for (const card of body.querySelectorAll('[data-mod]')) {
    card.addEventListener('click', () => {
      const mod = MODS.catalog.mods.find((x) => x.key === card.dataset.mod);
      if (mod) modsInstall(mod);
    });
  }
  const more = $('#modmore');
  if (more) more.addEventListener('click', () => { MODS.shown += 60; renderMods(); });
}

function paintModsLibrary(body) {
  const lib = MODS.library;
  if (!lib.mods || !lib.mods.length) {
    body.innerHTML = html`<div class="lib-empty">Пока пусто. Возьми мод из каталога или нажми «импорт».</div>`;
    return;
  }

  const rows = lib.mods.map((mod) => {
    const on = mod.state === 'enabled';
    return html`<div class="lib-row ${on ? '' : 'off'}">
      <div class="lib-slot ${mod.isSession ? 'session' : ''}">pak${String(mod.slot).padStart(2, '0')}</div>
      <div class="lib-info"><b>${esc(mod.title)}</b>
        <span>${esc(mod.fileName)} · ${fmtMb(mod.size)}</span></div>
      <div class="lib-actions">
        <label class="mods-master"><input type="checkbox" data-toggle="${mod.slot}" ${on ? 'checked' : ''} /><span>вкл</span></label>
        ${mod.isSession ? '' : `<button class="btn quiet" data-del="${mod.slot}">удалить</button>`}
      </div>
    </div>`;
  }).join('');

  body.innerHTML = html`<div class="lib-list">${rows}</div>`;

  for (const box of body.querySelectorAll('[data-toggle]')) {
    box.addEventListener('change', () => modsToggle(Number(box.dataset.toggle), box.checked));
  }
  for (const btn of body.querySelectorAll('[data-del]')) {
    btn.addEventListener('click', () => modsRemove(Number(btn.dataset.del)));
  }
}

function fmtMb(size) {
  if (!size) return '—';
  if (size >= 1048576) return (size / 1048576).toFixed(1) + ' МБ';
  if (size >= 1024) return Math.round(size / 1024) + ' КБ';
  return size + ' Б';
}

async function modsInstall(mod) {
  try {
    const res = await api.post('/api/catalog/install', { key: mod.key, priority: mod.priority });
    if (!res.success) { toast(res.message || 'не удалось начать установку', 'err'); return; }
    toast('качаю: ' + mod.name, '');
    modsWatch();
  } catch (err) {
    toast('установка не началась: ' + err.message, 'err');
  }
}

async function modsWatch() {
  clearTimeout(MODS.poll);
  try {
    const job = await api.get('/api/catalog/job');
    const bar = $('#modprogress');
    if (!bar) return;
    if (job.running) {
      bar.hidden = false;
      $('#modprogress-label').textContent = job.message || 'установка…';
      $('#modprogress-size').textContent = fmtMb(job.bytes);
      MODS.poll = setTimeout(modsWatch, 700);
      return;
    }
    bar.hidden = true;
    if (job.result) {
      toast(job.result, job.success ? '' : 'err');
      await loadModsLibrary();
      await loadModsCatalog(false);
      renderMods();
    }
  } catch (err) {
    const bar = $('#modprogress');
    if (bar) bar.hidden = true;
  }
}

async function modsMaster(on) {
  try {
    const res = await api.post('/api/library/master', { on });
    toast(res.message || (res.success ? 'готово' : 'не переключилось'), res.success ? '' : 'err');
    await loadModsLibrary();
    renderMods();
  } catch (err) {
    toast('переключатель не сработал: ' + err.message, 'err');
  }
}

async function modsToggle(slot, on) {
  try {
    const res = await api.post('/api/library/toggle', { slot, on });
    if (!res.success) toast(res.message || 'не переключилось', 'err');
    await loadModsLibrary();
    renderMods();
  } catch (err) {
    toast('не переключилось: ' + err.message, 'err');
  }
}

async function modsRemove(slot) {
  if (!confirm('Удалить pak' + String(slot).padStart(2, '0') + '? Файл пака будет стёрт.')) return;
  try {
    const res = await api.post('/api/library/remove', { slot });
    toast(res.message || 'удалено', res.success ? '' : 'err');
    await loadModsLibrary();
    renderMods();
  } catch (err) {
    toast('не удалилось: ' + err.message, 'err');
  }
}

async function modsImportFile() {
  try {
    const picked = await api.post('/api/library/browse', {});
    if (!picked.success || !picked.path) { toast('файл не выбран', 'err'); return; }
    const res = await api.post('/api/library/import', { path: picked.path });
    toast(res.message || 'установлено', res.success ? '' : 'err');
    await loadModsLibrary();
    await loadModsCatalog(false);
    renderMods();
  } catch (err) {
    toast('импорт не удался: ' + err.message, 'err');
  }
}

async function modsImportFolder() {
  try {
    const picked = await api.post('/api/dota/browse', {});
    if (!picked.success || !picked.path) { toast('папка не выбрана', 'err'); return; }
    const res = await api.post('/api/library/import', { path: picked.path });
    toast(res.message || 'установлено', res.success ? '' : 'err');
    await loadModsLibrary();
    await loadModsCatalog(false);
    renderMods();
  } catch (err) {
    toast('импорт не удался: ' + err.message, 'err');
  }
}
