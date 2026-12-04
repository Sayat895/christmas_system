import { api, connectionSettings, saveConnection } from './api.js';

const app = document.querySelector('#app');
const settingsDialog = document.querySelector('#settings-dialog');
const toastElement = document.querySelector('#toast');
let groupSummaries = [];
let activeGroup = null;
let toastTimer;

const escapeHtml = (value = '') => String(value).replace(/[&<>"']/g, character => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[character]);
const formatDate = value => new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long', year: 'numeric' }).format(new Date(value));
const todayInput = () => new Date(Date.now() - new Date().getTimezoneOffset() * 60000).toISOString().slice(0, 10);
const dateInput = value => new Date(value).toISOString().slice(0, 10);
const initials = value => (value || 'С').trim().slice(0, 1).toLocaleUpperCase('ru-RU');
const safeHttpUrl = value => {
  try {
    const url = new URL(value);
    return ['http:', 'https:'].includes(url.protocol) ? url.href : '';
  } catch { return ''; }
};

function toast(message) {
  toastElement.textContent = message;
  toastElement.classList.add('visible');
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => toastElement.classList.remove('visible'), 3200);
}

function showError(error) {
  toast(error instanceof Error ? error.message : 'Не удалось выполнить действие.');
}

function loading(message = 'Загружаем…') {
  app.innerHTML = `<div class="loading-card"><span class="spinner"></span><p>${escapeHtml(message)}</p></div>`;
}

function statusLabel(status) {
  if (status === 'waiting') return ['Ждём жеребьёвку', 'waiting'];
  if (status === 'completed') return ['Обмен завершён', ''];
  return ['Жеребьёвка прошла', ''];
}

async function loadHome() {
  loading('Загружаем ваши группы…');
  try {
    groupSummaries = await api.groups();
    renderHome();
    const inviteCode = new URLSearchParams(location.search).get('invite');
    if (inviteCode) openJoin(inviteCode);
  } catch (error) {
    app.innerHTML = `<section class="connection-state"><div class="connection-copy"><p class="eyebrow">Праздник уже близко</p><h1>Готовим подарки,<br>осталась одна настройка.</h1><p>${escapeHtml(error.message)}</p><div class="button-row"><button class="button button-primary" id="settings-from-error">Настройки подключения</button><button class="button button-light" id="retry">Проверить снова</button></div></div><div class="connection-scene" aria-hidden="true"><div class="scene-star">✦</div><div class="scene-tree"><span>●</span><span>●</span><span>●</span></div><div class="scene-gift">🎁</div><div class="scene-snow scene-snow-one">✳</div><div class="scene-snow scene-snow-two">✦</div></div></section>`;
    app.querySelector('#retry').addEventListener('click', loadHome);
    app.querySelector('#settings-from-error').addEventListener('click', () => document.querySelector('#settings-open').click());
    const inviteCode = new URLSearchParams(location.search).get('invite');
    if (inviteCode) openJoin(inviteCode);
  }
}

function renderHome() {
  const groupCards = groupSummaries.map(group => {
    const [label, style] = statusLabel(group.status);
    return `<button class="group-card" data-group="${escapeHtml(group.id)}" aria-label="Открыть группу ${escapeHtml(group.name)}">
      <div class="card-top"><span class="eyebrow">Обмен подарками</span><span class="status ${style}">${label}</span></div>
      <h3>${escapeHtml(group.name)}</h3><p>Бюджет до ${escapeHtml(group.budget)} ₸</p>
      <div class="card-bottom"><span class="role">${group.isOrganizer ? 'Организатор' : 'Участник'}</span><span class="role">${formatDate(group.giftExchangeDate)}</span></div>
    </button>`;
  }).join('');
  app.innerHTML = `<section class="hero"><div class="hero-copy"><p class="eyebrow">Подарки с душой · зима 2026</p><h1>Новый год теплее,<br>когда он общий.</h1><p>Соберите близких вокруг ёлки, обменяйтесь желаниями и подарите друг другу немного волшебства.</p></div><div class="holiday-scene" aria-hidden="true"><div class="hero-tree"><span class="tree-star">✦</span><i class="tree-bauble bauble-one"></i><i class="tree-bauble bauble-two"></i><i class="tree-bauble bauble-three"></i></div><div class="hero-gift">🎁</div><span class="hero-sparkle sparkle-one">✦</span><span class="hero-sparkle sparkle-two">✳</span></div>
    <div class="button-row"><button class="button button-primary" id="create-open">＋ Создать группу</button><button class="button button-quiet" id="join-open">Вступить по коду</button></div></section>
    <div class="toolbar"><h2>Ваши группы</h2><span class="role">${groupSummaries.length} ${groupSummaries.length === 1 ? 'группа' : 'групп'}</span></div>
    ${groupSummaries.length ? `<div class="group-grid">${groupCards}</div>` : `<section class="empty-state"><div class="empty-icon">❄</div><h3>Здесь пока тихо</h3><p>Создайте первую группу или присоединитесь к обмену по приглашению.</p><div class="button-row" style="justify-content:center"><button class="button button-primary" id="empty-create">Создать группу</button><button class="button button-quiet" id="empty-join">Ввести код</button></div></section>`}`;
  app.querySelector('#create-open')?.addEventListener('click', renderCreate);
  app.querySelector('#join-open')?.addEventListener('click', () => openJoin());
  app.querySelector('#empty-create')?.addEventListener('click', renderCreate);
  app.querySelector('#empty-join')?.addEventListener('click', () => openJoin());
  app.querySelectorAll('[data-group]').forEach(card => card.addEventListener('click', () => openGroup(card.dataset.group)));
}

function renderCreate() {
  app.innerHTML = `<button class="back-link" id="home">← Все группы</button><section class="hero" style="margin-top:25px"><div><p class="eyebrow">Начнём праздник</p><h1>Создать группу</h1><p>Задайте правила обмена и поделитесь приглашением с участниками.</p></div></section>
    <form id="create-form" class="panel stack"><label>Название группы<input name="name" required maxlength="100" placeholder="Например, Семья Ивановых"></label>
      <div class="field-grid"><label>Бюджет подарка, ₸<input name="budget" type="number" min="0" step="100" required placeholder="10000"></label><label>Ваше имя<input name="displayName" required maxlength="80" placeholder="Как вас будут видеть"></label>
      <label>Дата жеребьёвки<input name="drawDate" type="date" min="${todayInput()}" required></label><label>Дата вручения<input name="giftExchangeDate" type="date" min="${todayInput()}" required></label></div>
      <div class="button-row"><button class="button button-primary" type="submit">Создать группу</button><button class="button button-quiet" type="button" id="cancel">Отмена</button></div></form>`;
  app.querySelector('#home').addEventListener('click', renderHome);
  app.querySelector('#cancel').addEventListener('click', renderHome);
  app.querySelector('#create-form').addEventListener('submit', async event => {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    const drawDate = new Date(`${form.get('drawDate')}T12:00:00`).toISOString();
    const giftExchangeDate = new Date(`${form.get('giftExchangeDate')}T12:00:00`).toISOString();
    try {
      const group = await api.createGroup({ name: form.get('name'), budget: Number(form.get('budget')), displayName: form.get('displayName'), drawDate, giftExchangeDate });
      toast('Группа создана. Пригласите участников!');
      await openGroup(group.id);
    } catch (error) { showError(error); }
  });
}

function openJoin(inviteCode = '') {
  const dialog = document.createElement('dialog');
  dialog.className = 'dialog';
  dialog.innerHTML = `<form class="dialog-card" id="join-form"><div class="dialog-heading"><div><p class="eyebrow">Вас пригласили</p><h2>Вступить в группу</h2></div><button class="icon-button" type="button" data-close aria-label="Закрыть">×</button></div>
    <label>Код приглашения<input name="inviteCode" required value="${escapeHtml(inviteCode)}" autocomplete="off"></label><label>Ваше имя<input name="displayName" required maxlength="80" placeholder="Как вас будут видеть"></label><div class="button-row"><button class="button button-primary" type="submit">Присоединиться</button></div></form>`;
  document.body.append(dialog);
  dialog.showModal();
  dialog.querySelector('[data-close]').addEventListener('click', () => dialog.close());
  dialog.addEventListener('close', () => dialog.remove());
  dialog.querySelector('form').addEventListener('submit', async event => {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    try {
      const group = await api.joinGroup({ inviteCode: String(form.get('inviteCode')).trim(), displayName: form.get('displayName') });
      dialog.close();
      history.replaceState(null, '', '/');
      toast('Вы присоединились к группе.');
      await openGroup(group.id);
    } catch (error) { showError(error); }
  });
}

async function openGroup(groupId) {
  loading('Открываем вашу группу…');
  try {
    const [details, latestGroups] = await Promise.all([api.group(groupId), api.groups()]);
    groupSummaries = latestGroups;
    activeGroup = { ...details, summary: latestGroups.find(group => group.id === groupId) };
    renderGroup();
  } catch (error) { showError(error); await loadHome(); }
}

function renderGroup() {
  const group = activeGroup;
  const summary = group.summary || {};
  const inviteUrl = `${location.origin}/?invite=${encodeURIComponent(group.inviteCode)}`;
  const members = group.members || [];
  const options = members.map(member => `<option value="${escapeHtml(member.id)}">${escapeHtml(member.displayName)}</option>`).join('');
  app.innerHTML = `<button class="back-link" id="home">← Все группы</button>
    <section class="group-header"><div><p class="eyebrow">${group.isOrganizer ? 'Ваша группа · Организатор' : 'Ваша группа · Участник'}</p><h1>${escapeHtml(group.name)}</h1><p>Обмен ${formatDate(group.giftExchangeDate)} · бюджет ${escapeHtml(group.budget)} ₸</p></div>
      <div class="button-row"><button class="button button-quiet button-small" id="copy-invite">Копировать приглашение</button>${group.isOrganizer && summary.status === 'waiting' ? '<button class="button button-primary button-small" id="draw">Провести жеребьёвку</button>' : ''}</div></section>
    <section class="notice">Пары участников скрыты от организатора и других участников. Каждый видит только своего получателя.</section>
    <div class="group-layout"><div>
      <section class="panel"><div class="panel-title"><h2>Участники</h2><span class="role">${members.length}</span></div><div class="member-list">${members.map(member => `<div class="member"><span class="avatar">${escapeHtml(initials(member.displayName))}</span><span>${escapeHtml(member.displayName)}</span>${member.isOrganizer ? '<span class="member-meta">организатор</span>' : ''}</div>`).join('')}</div>
        ${group.isOrganizer ? `<div class="divider"></div><h3 style="font-size:13px;margin-bottom:12px">Исключения жеребьёвки</h3><div class="wishlist-list">${(group.exclusions || []).map(exclusion => `<div class="reveal-row"><span>${escapeHtml(exclusion.giver)} → ${escapeHtml(exclusion.recipient)}</span><button class="remove-item" data-remove-exclusion="${escapeHtml(exclusion.id)}" aria-label="Удалить исключение">×</button></div>`).join('') || '<p class="muted small-copy">Исключений пока нет.</p>'}</div><form id="exclusion-form" class="stack" style="margin-top:13px"><div class="field-grid"><label>Даритель<select name="giverId" required>${options}</select></label><label>Получатель<select name="recipientId" required>${options}</select></label></div><button class="button button-quiet button-small" type="submit">Добавить исключение</button></form>` : ''}
      </section>
      ${group.isOrganizer && summary.status === 'waiting' ? `<section class="panel"><div class="panel-title"><h2>Настройки группы</h2></div><form id="group-settings" class="stack"><label>Название<input name="name" maxlength="100" required value="${escapeHtml(group.name)}"></label><div class="field-grid"><label>Бюджет, ₸<input name="budget" type="number" min="0" step="100" required value="${escapeHtml(group.budget)}"></label><label>Дата жеребьёвки<input name="drawDate" type="date" required value="${dateInput(group.drawDate)}"></label><label>Дата вручения<input name="giftExchangeDate" type="date" required value="${dateInput(group.giftExchangeDate)}"></label></div><button class="button button-primary button-small" type="submit">Сохранить настройки</button><button id="delete-group" class="button button-danger button-small" type="button">Удалить группу</button></form></section>` : ''}
      <section class="panel"><div class="panel-title"><h2>Мой вишлист</h2></div><form id="wishlist-form" class="stack"><div id="wishlist-items"></div><button type="button" class="button button-quiet button-small" id="add-wishlist">＋ Добавить пожелание</button><label>Что точно не дарить<textarea name="doNotGift" maxlength="1000" placeholder="Например: сладости, ароматические свечи"></textarea></label><button class="button button-primary" type="submit">Сохранить вишлист</button></form></section>
      ${group.isOrganizer ? `<section class="panel"><div class="panel-title"><h2>Прогресс обмена</h2><span class="eyebrow">Без имён и пар</span></div><div id="progress-panel" class="muted small-copy">Загружаем…</div></section>` : ''}
      <section class="panel"><div class="panel-title"><h2>Раскрытие пар</h2></div><div id="reveal-panel" class="muted small-copy">Загрузка списка пар…</div>${group.isOrganizer ? `<div class="divider"></div><button id="reveal-toggle" class="button button-quiet button-small">${group.pairsRevealed ? 'Скрыть пары' : 'Открыть пары для всех'}</button>` : ''}</section>
    </div><aside><div id="recipient-panel" class="recipient-card"><span class="recipient-gift">🎁</span><p class="eyebrow">Ваш секретный получатель</p><div class="muted small-copy">${summary.status === 'waiting' ? 'Получатель появится после жеребьёвки.' : 'Загружаем карточку получателя…'}</div></div>
      <section class="panel"><div class="panel-title"><h2>Мой подарок</h2></div><p class="muted small-copy">Обновите статус, когда купите или получите подарок.</p><div class="button-row"><button id="purchased" class="button button-quiet button-small">Подарок куплен</button><button id="received" class="button button-primary button-small">Подарок получен</button></div></section>
      ${group.isOrganizer ? `<section class="panel"><p class="eyebrow">Код группы</p><p style="font-size:19px;font-weight:800;letter-spacing:.12em;margin:8px 0">${escapeHtml(group.inviteCode)}</p><p class="muted small-copy">Пришлите участникам код или ссылку-приглашение.</p></section>` : ''}
    </aside></div>`;

  app.querySelector('#home').addEventListener('click', () => { history.replaceState(null, '', '/'); renderHome(); });
  app.querySelector('#copy-invite').addEventListener('click', async () => {
    try { await navigator.clipboard.writeText(inviteUrl); toast('Ссылка скопирована.'); }
    catch { toast(`Код приглашения: ${group.inviteCode}`); }
  });
  app.querySelector('#draw')?.addEventListener('click', async () => {
    if (!confirm('Провести жеребьёвку? После неё список участников и исключения нельзя будет менять.')) return;
    try { await api.draw(group.id); toast('Жеребьёвка проведена!'); await openGroup(group.id); }
    catch (error) { showError(error); }
  });
  app.querySelector('#exclusion-form')?.addEventListener('submit', async event => {
    event.preventDefault(); const form = new FormData(event.currentTarget);
    try { await api.exclusion(group.id, { giverId: form.get('giverId'), recipientId: form.get('recipientId') }); toast('Исключение сохранено.'); }
    catch (error) { showError(error); }
  });
  app.querySelectorAll('[data-remove-exclusion]').forEach(button => button.addEventListener('click', async () => {
    try { await api.removeExclusion(group.id, button.dataset.removeExclusion); toast('Исключение удалено.'); await openGroup(group.id); }
    catch (error) { showError(error); }
  }));
  app.querySelector('#group-settings')?.addEventListener('submit', async event => {
    event.preventDefault(); const form = new FormData(event.currentTarget);
    try {
      await api.updateGroup(group.id, { name: form.get('name'), budget: Number(form.get('budget')), drawDate: new Date(`${form.get('drawDate')}T12:00:00`).toISOString(), giftExchangeDate: new Date(`${form.get('giftExchangeDate')}T12:00:00`).toISOString() });
      toast('Настройки группы сохранены.'); await openGroup(group.id);
    } catch (error) { showError(error); }
  });
  app.querySelector('#delete-group')?.addEventListener('click', async () => {
    if (!confirm('Удалить группу? Это действие нельзя отменить.')) return;
    try { await api.deleteGroup(group.id); toast('Группа удалена.'); await loadHome(); }
    catch (error) { showError(error); }
  });
  setupWishlist();
  app.querySelector('#purchased').addEventListener('click', () => updateGiftStatus(api.purchased(group.id), 'Статус «подарок куплен» сохранён.'));
  app.querySelector('#received').addEventListener('click', () => updateGiftStatus(api.received(group.id), 'Здорово, подарок получен!'));
  app.querySelector('#reveal-toggle')?.addEventListener('click', async () => {
    try { await api.setRevealed(group.id, !group.pairsRevealed); toast('Настройка раскрытия обновлена.'); await openGroup(group.id); }
    catch (error) { showError(error); }
  });
  loadRecipient();
  if (group.isOrganizer) loadProgress();
  loadReveal();
}

function setupWishlist() {
  const list = app.querySelector('#wishlist-items');
  const saveButton = app.querySelector('#wishlist-form button[type="submit"]');
  const addRow = (item = {}) => {
    const row = document.createElement('div');
    row.className = 'wishlist-row';
    row.innerHTML = '<label>Пожелание<input name="itemName" maxlength="140" placeholder="Например, книга"></label><label>Ссылка<input name="itemUrl" type="url" placeholder="https://"></label><label>Размеры<input name="itemSizes" maxlength="100" placeholder="Размер, цвет"></label><label>Комментарий<input name="itemComment" maxlength="300" placeholder="Издание или детали"></label><button type="button" class="remove-item" aria-label="Удалить пожелание">×</button>';
    row.querySelector('[name="itemName"]').value = item.name || '';
    row.querySelector('[name="itemUrl"]').value = item.url || '';
    row.querySelector('[name="itemSizes"]').value = item.sizes || '';
    row.querySelector('[name="itemComment"]').value = item.comment || '';
    row.querySelector('.remove-item').addEventListener('click', () => row.remove());
    list.append(row);
  };
  app.querySelector('#add-wishlist').addEventListener('click', addRow);
  api.getWishlist(activeGroup.id).then(saved => {
    list.replaceChildren();
    if (saved.items.length) saved.items.forEach(addRow);
    else addRow();
    app.querySelector('#wishlist-form').elements.doNotGift.value = saved.doNotGift || '';
  }).catch(error => {
    list.innerHTML = `<p class="muted small-copy">Не удалось загрузить вишлист: ${escapeHtml(error.message)}</p>`;
    saveButton.disabled = true;
  });
  app.querySelector('#wishlist-form').addEventListener('submit', async event => {
    event.preventDefault();
    const rows = [...list.querySelectorAll('.wishlist-row')];
    const items = rows.map(row => ({ name: row.querySelector('[name="itemName"]').value.trim(), url: row.querySelector('[name="itemUrl"]').value.trim() || null, comment: row.querySelector('[name="itemComment"]').value.trim() || null, sizes: row.querySelector('[name="itemSizes"]').value.trim() || null })).filter(item => item.name);
    const doNotGift = event.currentTarget.elements.doNotGift.value;
    try { await api.wishlist(activeGroup.id, { doNotGift, items }); toast('Вишлист сохранён.'); }
    catch (error) { showError(error); }
  });
}

async function updateGiftStatus(operation, message) {
  try { await operation; toast(message); }
  catch (error) { showError(error); }
}

async function loadRecipient() {
  const panel = app.querySelector('#recipient-panel');
  if (activeGroup.summary?.status === 'waiting') return;
  try {
    const recipient = await api.recipient(activeGroup.id);
    panel.innerHTML = `<span class="recipient-gift">🎁</span><p class="eyebrow">Ваш секретный получатель</p><h2>${escapeHtml(recipient.displayName)}</h2>${recipient.avatarUrl ? `<img src="${escapeHtml(recipient.avatarUrl)}" alt="" width="52" height="52" style="border-radius:50%">` : ''}
      ${recipient.doNotGift ? `<div class="divider"></div><p><strong>Не дарить:</strong> ${escapeHtml(recipient.doNotGift)}</p>` : ''}<div class="divider"></div><p class="eyebrow">Вишлист</p><div class="wishlist-list">${recipient.wishlist.length ? recipient.wishlist.map(item => { const url = safeHttpUrl(item.url || ''); return `<div class="small-copy"><strong>${escapeHtml(item.name)}</strong>${item.comment ? `<br>${escapeHtml(item.comment)}` : ''}${item.sizes ? `<br>Размер: ${escapeHtml(item.sizes)}` : ''}${url ? `<br><a href="${escapeHtml(url)}" target="_blank" rel="noopener noreferrer">Открыть ссылку ↗</a>` : ''}</div>`; }).join('') : '<span class="muted small-copy">Пока без пожеланий.</span>'}</div>`;
  } catch (error) { panel.innerHTML = `<span class="recipient-gift">🎁</span><p class="eyebrow">Ваш секретный получатель</p><p class="muted small-copy">${escapeHtml(error.message)}</p>`; }
}

async function loadProgress() {
  const panel = app.querySelector('#progress-panel');
  try {
    const progress = await api.progress(activeGroup.id);
    const bought = progress.total ? Math.round(progress.purchased / progress.total * 100) : 0;
    const received = progress.total ? Math.round(progress.received / progress.total * 100) : 0;
    panel.innerHTML = `<div class="progress-label"><span>Подарки куплены</span><span>${progress.purchased} / ${progress.total}</span></div><div class="progress-track"><div class="progress-fill" style="width:${bought}%"></div></div><div class="progress-label" style="margin-top:15px"><span>Подарки получены</span><span>${progress.received} / ${progress.total}</span></div><div class="progress-track"><div class="progress-fill" style="width:${received}%"></div></div>`;
  } catch (error) { panel.textContent = error.message; }
}

async function loadReveal() {
  const panel = app.querySelector('#reveal-panel');
  try {
    const pairs = await api.reveal(activeGroup.id);
    panel.innerHTML = pairs.length ? pairs.map(pair => `<div class="reveal-row"><span>${escapeHtml(pair.giver)}</span><span>→</span><strong>${escapeHtml(pair.recipient)}</strong></div>`).join('') : 'Пары появятся после жеребьёвки.';
  } catch (error) { panel.textContent = error.message; }
}

document.querySelector('#settings-open').addEventListener('click', () => {
  const form = document.querySelector('#settings-form');
  const settings = connectionSettings();
  form.elements.baseUrl.value = settings.baseUrl;
  form.elements.token.value = settings.token;
  settingsDialog.showModal();
});
document.querySelectorAll('[data-close]').forEach(button => button.addEventListener('click', () => settingsDialog.close()));
document.querySelector('#settings-form').addEventListener('submit', event => {
  event.preventDefault();
  const form = new FormData(event.currentTarget);
  saveConnection(String(form.get('baseUrl')).trim(), String(form.get('token')).trim());
  settingsDialog.close();
  toast('Настройки сохранены.');
  loadHome();
});

loadHome();
