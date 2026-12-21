'use strict';

/* =====================================================================
   ТЕСТОВЫЕ РАБОТЫ (только фронтенд, localStorage)
   ===================================================================== */

const DEMO_TASKS = [
  { gameId: 1, formId: 101, taskId: 1, condition: 'Назовите столицу Франции.', correct: 'Париж' },
  { gameId: 1, formId: 102, taskId: 2, condition: 'Сколько будет 7 × 8?', correct: '56' },
  { gameId: 1, formId: 103, taskId: 3, condition: 'Какой химический символ у воды?', correct: 'H₂O' },
];

const DEMO_ANSWERS = {
  1: {
    correct: ['Париж', 'париж', ' Париж ', 'Париж, Франция'],
    wrong: ['Лондон', 'Прага', 'Парижж', 'Парижск', 'Нью-Йорк', 'Париж?'],
  },
  2: {
    correct: ['56', '56.', '56 (семью восемь)'],
    wrong: ['48', '54', '5 6', 'пятьдесят шесть', '15', '58'],
  },
  3: {
    correct: ['H₂O', 'H2O', 'h2o', 'Вода — H2O'],
    wrong: ['CO2', 'H2O2', 'O2', 'Н2О2', 'HO'],
  },
};

const DEMO_EXPLANATION = 'Сравнил с эталоном, ответ совпадает полностью.';

function wrapText(text, width) {
  const words = String(text).split(/\s+/);
  const lines = [];
  let line = '';
  for (const word of words) {
    if ((line + ' ' + word).trim().length > width) { lines.push(line.trim()); line = word; }
    else line += ' ' + word;
  }
  if (line.trim()) lines.push(line.trim());
  return lines;
}

/* Простая «фотография» работы в виде SVG data URL — без обращений на сервер. */
function demoPhoto(task, answer, index) {
  const lines = wrapText(answer.replace(/\n/g, ' '), 24).slice(0, 3);
  const svg = `<svg xmlns="http://www.w3.org/2000/svg" width="720" height="420" viewBox="0 0 720 420">
<rect width="720" height="420" fill="#fffdf6"/>
<rect x="18" y="18" width="684" height="384" fill="none" stroke="#e2dccb" stroke-width="2"/>
<text x="44" y="62" font-family="Arial, sans-serif" font-size="18" fill="#8a8578">Форма № ${task.formId} · тестовая работа ${index}</text>
<line x1="44" y1="80" x2="676" y2="80" stroke="#e2dccb" stroke-width="2"/>
<text x="44" y="124" font-family="Arial, sans-serif" font-size="22" fill="#4c5a66">${esc(task.condition)}</text>
${lines.map((line, n) => `<text x="44" y="${196 + n * 64}" font-family="Georgia, serif" font-size="44" fill="#1b3f6b">${esc(line)}</text>`).join('')}
<text x="44" y="368" font-family="Arial, sans-serif" font-size="16" fill="#b0a898">Решение участника</text>
</svg>`;
  return 'data:image/svg+xml;charset=utf-8,' + encodeURIComponent(svg);
}

function buildDemoItems(count = 100) {
  const items = [];
  for (let n = 1; n <= count; n += 1) {
    const task = DEMO_TASKS[(n - 1) % DEMO_TASKS.length];
    const variants = DEMO_ANSWERS[task.taskId];
    const isRight = n % 2 === 0 || n % 5 === 0;          // ~60 % совпадает с эталоном
    const list = isRight ? variants.correct : variants.wrong;
    let answer = list[(n + task.taskId) % list.length];
    if (n % 17 === 0) answer = answer + '\nПояснение: ' + DEMO_EXPLANATION;
    items.push({
      id: n,
      teamId: 'demo-' + String(n).padStart(3, '0'),
      gameId: task.gameId,
      formId: task.formId,
      taskId: task.taskId,
      taskCondition: task.condition,
      correctAnswer: task.correct,
      answer,
      photoUrl: n % 12 === 0 ? demoPhoto(task, answer, n) : null,
    });
  }
  return items;
}

function createDemo(count = 100) {
  state.demo = buildDemoItems(count);
  writeLS(LS.demo, state.demo);
  rebuildPool();
  updateDemoInfo();
  const firstOpen = state.pool.findIndex((item) => !state.decisions[item.key]);
  go(firstOpen >= 0 ? firstOpen : 0);
  toast(`Создано ${count} тестовых работ (только в браузере).`);
}

function clearDemo() {
  for (const demo of state.demo) delete state.decisions['demo-' + demo.id];
  state.demo = [];
  localStorage.removeItem(LS.demo);
  writeLS(LS.decisions, state.decisions);
  rebuildPool();
  restorePosition();
  renderCheck();
  updateDemoInfo();
  toast('Тестовые работы удалены.');
}

function resetProgress() {
  state.decisions = {};
  writeLS(LS.decisions, state.decisions);
  localStorage.removeItem(LS.position);
  state.finished = false;
  state.idx = 0;
  renderCheck();
  toast('Локальный прогресс проверки сброшен.');
}

function updateDemoInfo() {
  const node = $('#demoInfo');
  if (node) node.textContent = state.demo.length ? `создано: ${state.demo.length}` : 'не созданы';
}

