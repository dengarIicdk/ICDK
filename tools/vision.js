// Локальные «глаза» через LM Studio (OpenAI-совместимый API).
// Запуск: node tools/vision.js <путь к png> ["вопрос"]
// Модель: переменная LMSTUDIO_MODEL или первая загруженная с vl/vision в имени.
// Сервер: LMSTUDIO_URL (по умолчанию http://127.0.0.1:1234/v1).
const fs = require('node:fs');

const url = process.env.LMSTUDIO_URL || 'http://127.0.0.1:1234/v1';
const file = process.argv[2];
const question = process.argv[3] ||
  'Ты QA-инженер. Опиши, что видно на скриншоте интерфейса: обрезан ли текст, есть ли пустые карточки, наложения, кривые отступы. Отвечай по-русски, коротко и по делу.';

if (!file) { console.error('usage: node tools/vision.js <png> ["вопрос"]'); process.exit(2); }

async function pickModel() {
  if (process.env.LMSTUDIO_MODEL) return process.env.LMSTUDIO_MODEL;
  const res = await fetch(url + '/models');
  const data = await res.json();
  const ids = (data.data || []).map((m) => m.id);
  const vlm = ids.find((id) => /vl|vision|llava|minicpm|gemma-3/i.test(id));
  if (!vlm) {
    throw new Error('в LM Studio нет загруженной vision-модели. Список: ' + (ids.join(', ') || 'пусто'));
  }
  return vlm;
}

(async () => {
  const model = await pickModel();
  const b64 = fs.readFileSync(file).toString('base64');
  const body = {
    model,
    temperature: 0.1,
    max_tokens: 600,
    messages: [{
      role: 'user',
      content: [
        { type: 'text', text: question },
        { type: 'image_url', image_url: { url: 'data:image/png;base64,' + b64 } },
      ],
    }],
  };
  const res = await fetch(url + '/chat/completions', {
    method: 'POST',
    headers: { 'content-type': 'application/json' },
    body: JSON.stringify(body),
  });
  const data = await res.json();
  if (data.error) throw new Error(data.error.message || JSON.stringify(data.error));
  console.log(data.choices?.[0]?.message?.content?.trim() || JSON.stringify(data));
})().catch((err) => { console.error('ERR', err.message); process.exit(1); });
