// Аудит каталога по живому ICDK: /api/diagnostics сверяет «каталог знает» и «на полке лежит».
// Запуск: node tools/audit.js [http://127.0.0.1:17890]
// Код выхода 1, если есть пропуски — удобно для быстрой петли вместо скриншотов.
const base = process.argv[2] || process.env.BASE || 'http://127.0.0.1:17890';

(async () => {
  const res = await fetch(base + '/api/diagnostics');
  if (!res.ok) throw new Error('diagnostics ' + res.status);
  const d = await res.json();
  if (!d.ready) throw new Error('каталог не готов: ' + (d.problems || []).join('; '));

  const heroes = (await (await fetch(base + '/api/heroes')).json()).heroes || [];
  const personas = (await (await fetch(base + '/api/heroes')).json()).personas || [];

  console.log(`ICDK ${d.version} · build ${d.buildId} · предметов ${d.catalogItems}`);
  console.log(`героев ${d.heroes} · личностей ${d.globalPersonas} · строк ${d.rows.length}`);
  console.log(`персон в списке: ${personas.length}`);

  const missingArcana = d.rows.filter((r) => r.missingArcana.length);
  const missingPersona = d.rows.filter((r) => r.missingPersona.length);
  const emptyShelves = d.rows.filter((r) => r.emptyShelves.length);
  const emptySections = d.rows.filter((r) => (r.emptySections || []).length);
  const noSlots = d.rows.filter((r) => r.slots === 0);

  if (missingArcana.length) {
    console.log('\nНЕТ АРКАН:');
    for (const r of missingArcana) console.log(`  ${r.folder} (${r.name}): ${r.missingArcana.join(',')}`);
  }
  if (missingPersona.length) {
    console.log('\nНЕТ ЛИЧНОСТЕЙ:');
    for (const r of missingPersona) console.log(`  ${r.folder}: ${r.missingPersona.join(',')}`);
  }
  if (emptyShelves.length) {
    console.log('\nПУСТЫЕ ПОЛКИ:');
    for (const r of emptyShelves) console.log(`  ${r.folder}: ${r.emptyShelves.join(',')}`);
  }
  if (noSlots.length) {
    console.log('\nбез слотов (нет носимых моделей): ' + noSlots.map((r) => r.folder).join(', '));
  }

  const bad = missingArcana.length + missingPersona.length + emptyShelves.length + (d.problems || []).length;
  if (emptySections.length) {
    console.log('\\nПУСТЫЕ РАЗДЕЛЫ (вкладки без карточек):');
    for (const r of emptySections) console.log(`  ${r.folder}: ${r.emptySections.join(', ')}`);
  }

  const bad2 = bad + emptySections.length;
  if (bad2 === 0) {
    console.log('\nOK: пропусков нет');
    return;
  }
  console.log('\nПРОБЛЕМЫ:');
  for (const p of d.problems) console.log('  ' + p);
  process.exit(1);
})().catch((err) => { console.error('ERR', err.message); process.exit(2); });
