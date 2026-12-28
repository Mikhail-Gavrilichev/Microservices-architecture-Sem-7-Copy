document.addEventListener('click', async (event) => {
  const nav = event.target.closest('[data-tab]'); if (nav) { switchTab(nav.dataset.tab); return; }
  const open = event.target.closest('[data-open]'); if (open) {
    if (['taskDialog', 'setsDialog'].includes(open.dataset.open)) {
      try { await ensureGameOptions(); } catch (error) { toast('Не удалось загрузить игры: ' + error.message, true); return; }
    }
    if (open.dataset.open === 'taskDialog') { const form = $('#taskForm'); form.reset(); form.elements.id.value = ''; form.elements.gameId.disabled = false; $('#taskDialogTitle').textContent = 'Новая задача'; $('#taskDialogEyebrow').textContent = 'НОВАЯ ЗАПИСЬ'; }
    document.getElementById(open.dataset.open).showModal(); return;
  }
  const close = event.target.closest('[data-close]'); if (close) { close.closest('dialog').close(); return; }
  const action = event.target.closest('[data-action]'); if (!action) return;
  // Даже если кнопка окажется внутри HTML-формы, не выполняем нативную отправку.
  event.preventDefault();
  action.disabled = true;
  try { await run(action.dataset.action, Number(action.dataset.id), action); } catch (error) { toast(error.message, true); } finally { action.disabled = false; }
});
$('#gamePrev').addEventListener('click', () => {
  if (state.gamePage > 1) loadGamesPage(state.gamePage - 1).catch(error => toast('Не удалось загрузить игры: ' + error.message, true));
});
$('#gameNext').addEventListener('click', () => {
  const pages = Math.max(1, Math.ceil(state.gameTotal / state.gamePageSize));
  if (state.gamePage < pages) loadGamesPage(state.gamePage + 1).catch(error => toast('Не удалось загрузить игры: ' + error.message, true));
});
const loadGameOptionsOnFocus = () => ensureGameOptions().catch(error => toast('Не удалось загрузить игры: ' + error.message, true));
$('#taskFilter').addEventListener('focus', loadGameOptionsOnFocus);
$('#setGameFilter').addEventListener('focus', loadGameOptionsOnFocus);
$('#taskForm').elements.gameId.addEventListener('focus', loadGameOptionsOnFocus);
$('#setsForm').elements.gameId.addEventListener('focus', loadGameOptionsOnFocus);
$('#taskFilter').addEventListener('change', (event) => {
  state.taskGameId = Number(event.currentTarget.value) || null;
  loadTasks(state.taskGameId).catch(error => toast('Не удалось загрузить задачи: ' + error.message, true));
});
$('#setGameFilter').addEventListener('change', (event) => {
  state.setGameId = Number(event.currentTarget.value) || null;
  state.setPage = 1;
  loadSetView().catch(error => toast('Не удалось загрузить комплекты: ' + error.message, true));
});
$('#setPrev').addEventListener('click', () => {
  if (state.setPage > 1) { state.setPage--; loadSetsPage(); }
});
$('#setNext').addEventListener('click', () => {
  const pages = Math.max(1, Math.ceil(state.setTotal / state.setPageSize));
  if (state.setPage < pages) { state.setPage++; loadSetsPage(); }
});
$('#gameForm').addEventListener('submit', async (event) => {
  event.preventDefault(); const form = event.currentTarget;
  try { await api('/games', 'POST', { name: form.elements.name.value, description: form.elements.description.value }); state.gamePage = 1; form.closest('dialog').close(); form.reset(); toast('Игра создана.'); await refresh(); } catch (error) { toast(error.message, true); }
});
$('#taskForm').addEventListener('submit', async (event) => {
  event.preventDefault(); const form = event.currentTarget; const id = form.elements.id.value;
  const gameId = Number(form.elements.gameId.value);
  try {
    if (id) {
      await api(`/tasks/${id}`, 'PUT', { title: form.elements.title.value, condition: form.elements.condition.value, points: Number(form.elements.points.value) });
      await api(`/tasks/${id}/answer`, 'PUT', { value: form.elements.correctAnswer.value });
    } else {
      await api('/tasks', 'POST', { gameId, title: form.elements.title.value, condition: form.elements.condition.value, correctAnswer: form.elements.correctAnswer.value, points: Number(form.elements.points.value) });
    }
    state.taskGameId = gameId;
    form.closest('dialog').close(); form.reset(); toast(id ? 'Задача обновлена.' : 'Задача создана.'); await refresh();
  } catch (error) { toast(error.message, true); }
});
$('#setsForm').addEventListener('submit', async (event) => {
  event.preventDefault(); const form = event.currentTarget;
  const teamIds = form.elements.teams.value.split(/[,\n;]+/).map(x => x.trim()).filter(Boolean);
  try {
    const gameId = Number(form.elements.gameId.value);
    await api('/formsets/generate', 'POST', { gameId, teamIds });
    state.setGameId = gameId; state.setPage = 1;
    form.closest('dialog').close(); form.reset(); switchTab('sets', false); toast('Комплекты созданы для всех команд.'); await refresh();
  } catch (error) { toast(error.message, true); }
});
$('#textForm').addEventListener('submit', async (event) => {
  event.preventDefault(); const form = event.currentTarget; const { id, kind } = state.textEdit;
  try { await api(`/games/${id}/${kind === 'rules' ? 'rules' : 'form-rules'}`, 'PUT', { value: form.elements.value.value }); form.closest('dialog').close(); toast('Правила сохранены.'); await refresh(); } catch (error) { toast(error.message, true); }
});
refresh().catch(error => toast('Не удалось подключиться к API: ' + error.message, true));
