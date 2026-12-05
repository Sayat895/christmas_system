import { api, connectionSettings, saveConnection } from './api.js';

const app = document.querySelector('#app');
const settingsDialog = document.querySelector('#settings-dialog');
const toastElement = document.querySelector('#toast');
let groupSummaries = [];
let activeGroup = null;
let toastTimer;
let inviteQrObjectUrl = null;

const escapeHtml = (value = '') => String(value).replace(/[&<>"']/g, character => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[character]);
const formatDate = value => new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long', year: 'numeric' }).format(new Date(value));
const todayInput = () => new Date(Date.now() - new Date().getTimezoneOffset() * 60000).toISOString().slice(0, 10);
const dateInput = value => new Date(value).toISOString().slice(0, 10);
const initials = value => (value || 'С').trim().slice(0, 1).toLocaleUpperCase('ru-RU');
const safeHttpUrl = value => {
  try {
    const url = new URL(value);
    return ['http:', 'https:'].includes(url.protocol) ? url.href : '';
  } catch {
    return '';
  }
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

async function runButtonAction(button, action) {
  if (button.disabled) return;
  button.disabled = true;
  try {
    await action();
  } finally {
    button.disabled = false;
  }
}

function loading(message = 'Загружаем…') {
  app.innerHTML = `<div class="loading-card"><span class="spinner"></span><p>${escapeHtml(message)}</p></div>`;
}

function releaseInviteQr() {
  if (inviteQrObjectUrl) {
    URL.revokeObjectURL(inviteQrObjectUrl);
    inviteQrObjectUrl = null;
  }
}

function statusLabel(status) {
  if (status === 'waiting') return ['Ждём жеребьёвку', 'waiting'];
  if (status === 'completed') return ['Обмен завершён', ''];
  return ['Жеребьёвка прошла', ''];
}

function setSignedIn(isSignedIn) {
  document.querySelector('#profile-open').hidden = !isSignedIn;
  document.querySelector('#logout').hidden = !isSignedIn;
}

function openProfile(profile) {
  const dialog = document.createElement('dialog');
  dialog.className = 'dialog';
  dialog.innerHTML = `<section class="dialog-card">
    <div class="dialog-heading"><div><p class="eyebrow">Ваш аккаунт</p><h2>Профиль</h2></div><button class="icon-button" type="button" data-close aria-label="Закрыть">×</button></div>
    <p><strong>Имя:</strong> ${escapeHtml(profile.displayName)}</p>
    <p><strong>Email:</strong> ${escapeHtml(profile.email)}</p>
  </section>`;
  document.body.append(dialog);
  dialog.showModal();
  dialog.querySelector('[data-close]').addEventListener('click', () => dialog.close());
  dialog.addEventListener('close', () => dialog.remove());
}

function renderAuth(message = '') {
  releaseInviteQr();
  setSignedIn(false);
  app.innerHTML = `<section class="auth-card panel stack">
    <p class="eyebrow">Добро пожаловать</p>
    <h1 id="auth-title">Войти в Тайного Санту</h1>
    <p class="muted">Войдите или создайте аккаунт, чтобы открыть свои группы.</p>
    <form id="auth-form" class="stack">
      <label id="auth-name-label" hidden>Ваше имя<input name="displayName" minlength="2" maxlength="80" autocomplete="name"></label>
      <label>Email<input name="email" type="email" required maxlength="254" autocomplete="email" placeholder="name@example.com"></label>
      <label>Пароль<input name="password" type="password" required minlength="10" maxlength="128" autocomplete="current-password"></label>
      <p id="auth-error" class="auth-error" role="alert">${escapeHtml(message)}</p>
      <button class="button button-primary" id="auth-submit" type="submit">Войти</button>
    </form>
    <button class="auth-switch" id="auth-switch" type="button">Нет аккаунта? Зарегистрироваться</button>
  </section>`;

  const form = app.querySelector('#auth-form');
  const nameLabel = app.querySelector('#auth-name-label');
  const passwordInput = form.elements.password;
  const title = app.querySelector('#auth-title');
  const submit = app.querySelector('#auth-submit');
  const switchButton = app.querySelector('#auth-switch');
  let isRegistering = false;

  switchButton.addEventListener('click', () => {
    isRegistering = !isRegistering;
    nameLabel.hidden = !isRegistering;
    nameLabel.querySelector('input').required = isRegistering;
    passwordInput.autocomplete = isRegistering ? 'new-password' : 'current-password';
    title.textContent = isRegistering ? 'Создать аккаунт' : 'Войти в Тайного Санту';
    submit.textContent = isRegistering ? 'Зарегистрироваться' : 'Войти';
    switchButton.textContent = isRegistering ? 'Уже есть аккаунт? Войти' : 'Нет аккаунта? Зарегистрироваться';
    app.querySelector('#auth-error').textContent = '';
  });

  form.addEventListener('submit', async event => {
    event.preventDefault();
    const formData = new FormData(form);
    const credentials = {
      email: String(formData.get('email')).trim(),
      password: String(formData.get('password'))
    };
    if (isRegistering) credentials.displayName = String(formData.get('displayName')).trim();

    submit.disabled = true;
    app.querySelector('#auth-error').textContent = '';
    try {
      const result = isRegistering ? await api.register(credentials) : await api.login(credentials);
      saveConnection(connectionSettings().baseUrl, result.accessToken);
      await loadHome();
    } catch (error) {
      app.querySelector('#auth-error').textContent = error.message;
    } finally {
      submit.disabled = false;
    }
  });
}

function renderWishlistItem(wishlistItem) {
  const url = safeHttpUrl(wishlistItem.url || '');
  const comment = wishlistItem.comment ? `<br>${escapeHtml(wishlistItem.comment)}` : '';
  const sizes = wishlistItem.sizes ? `<br>Размер: ${escapeHtml(wishlistItem.sizes)}` : '';
  const link = url ? `<br><a href="${escapeHtml(url)}" target="_blank" rel="noopener noreferrer">Открыть ссылку ↗</a>` : '';

  return `<div class="small-copy"><strong>${escapeHtml(wishlistItem.name)}</strong>${comment}${sizes}${link}</div>`;
}

async function loadHome() {
  releaseInviteQr();
  if (!connectionSettings().token) {
    renderAuth();
    return;
  }
  setSignedIn(true);
  loading('Загружаем ваши группы…');
  try {
    groupSummaries = await api.groups();
    renderHome();
    const inviteCode = new URLSearchParams(location.search).get('invite');
    if (inviteCode) openJoin(inviteCode);
  } catch (error) {
    if (error.status === 401) {
      saveConnection(connectionSettings().baseUrl, '');
      renderAuth(error.message);
      return;
    }
    app.innerHTML = `<section class="connection-state"><div class="connection-copy"><p class="eyebrow">Тайный Санта</p><h1>Не удалось загрузить ваши группы.</h1><p>${escapeHtml(error.message)}</p><div class="button-row"><button class="button button-primary" id="settings-from-error">Настройки подключения</button><button class="button button-light" id="retry">Попробовать снова</button></div></div><div class="connection-scene" aria-hidden="true"><div class="scene-star">✦</div><div class="scene-tree"><span>●</span><span>●</span><span>●</span></div><div class="scene-gift">🎁</div><div class="scene-snow scene-snow-one">✳</div><div class="scene-snow scene-snow-two">✦</div></div></section>`;
    app.querySelector('#retry').addEventListener('click', loadHome);
    app.querySelector('#settings-from-error').addEventListener('click', () => document.querySelector('#settings-open').click());
    const inviteCode = new URLSearchParams(location.search).get('invite');
    if (inviteCode) openJoin(inviteCode);
  }
}

function renderHome() {
  releaseInviteQr();
  const groupCards = groupSummaries.map(groupSummary => {
    const [label, style] = statusLabel(groupSummary.status);
    return `<button class="group-card" data-group="${escapeHtml(groupSummary.id)}" aria-label="Открыть группу ${escapeHtml(groupSummary.name)}">
      <div class="card-top"><span class="eyebrow">Обмен подарками</span><span class="status ${style}">${label}</span></div>
      <h3>${escapeHtml(groupSummary.name)}</h3><p>Бюджет до ${escapeHtml(groupSummary.budget)} ₸</p>
      <div class="card-bottom"><span class="role">${groupSummary.isOrganizer ? 'Организатор' : 'Участник'}</span><span class="role">${formatDate(groupSummary.giftExchangeDate)}</span></div>
    </button>`;
  }).join('');
  app.innerHTML = `<section class="hero"><div class="hero-copy"><p class="eyebrow">Тайный Санта · сезон 2026</p><h1>Соберите свою компанию<br>для Тайного Санты.</h1><p>Укажите бюджет и дату обмена, отправьте друзьям приглашение. После жеребьёвки каждый увидит только своего получателя.</p></div><div class="holiday-scene" aria-hidden="true"><div class="hero-tree"><span class="tree-star">✦</span><i class="tree-bauble bauble-one"></i><i class="tree-bauble bauble-two"></i><i class="tree-bauble bauble-three"></i></div><div class="hero-gift">🎁</div><span class="hero-sparkle sparkle-one">✦</span><span class="hero-sparkle sparkle-two">✳</span></div>
    <div class="button-row"><button class="button button-primary" id="create-open">＋ Создать группу</button><button class="button button-quiet" id="join-open">Вступить по коду</button></div></section>
    <div class="toolbar"><h2>Ваши группы</h2><span class="role">${groupSummaries.length} ${groupSummaries.length === 1 ? 'группа' : 'групп'}</span></div>
    ${groupSummaries.length ? `<div class="group-grid">${groupCards}</div>` : `<section class="empty-state"><div class="empty-icon">❄</div><h3>Здесь пока тихо</h3><p>Создайте первую группу или присоединитесь к обмену по приглашению.</p><div class="button-row button-row-centered"><button class="button button-primary" id="empty-create">Создать группу</button><button class="button button-quiet" id="empty-join">Ввести код</button></div></section>`}`;
  app.querySelector('#create-open')?.addEventListener('click', renderCreate);
  app.querySelector('#join-open')?.addEventListener('click', () => openJoin());
  app.querySelector('#empty-create')?.addEventListener('click', renderCreate);
  app.querySelector('#empty-join')?.addEventListener('click', () => openJoin());
  app.querySelectorAll('[data-group]').forEach(card => card.addEventListener('click', () => openGroup(card.dataset.group)));
}

function renderCreate() {
  app.innerHTML = `<button class="back-link" id="home">← Все группы</button><section class="hero create-hero"><div><p class="eyebrow">Начнём праздник</p><h1>Создать группу</h1><p>Задайте правила обмена и поделитесь приглашением с участниками.</p></div></section>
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
      const createButton = event.currentTarget.querySelector('button[type="submit"]');
      await runButtonAction(createButton, async () => {
        const group = await api.createGroup({ name: form.get('name'), budget: Number(form.get('budget')), displayName: form.get('displayName'), drawDate, giftExchangeDate });
        toast('Группа создана. Пригласите участников!');
        await openGroup(group.id);
      });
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
      const submitButton = event.currentTarget.querySelector('button[type="submit"]');
      await runButtonAction(submitButton, async () => {
        const group = await api.joinGroup({ inviteCode: String(form.get('inviteCode')).trim(), displayName: form.get('displayName') });
        dialog.close();
        history.replaceState(null, '', '/');
        toast('Вы присоединились к группе.');
        await openGroup(group.id);
      });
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

function renderGroupHeader(group, summary) {
  const role = group.isOrganizer ? 'Организатор' : 'Участник';
  const drawButton = group.isOrganizer && summary.status === 'waiting'
    ? '<button class="button button-primary button-small" id="draw">Провести жеребьёвку</button>'
    : '';
  const menuActions = [
    '<button class="button button-quiet button-small" data-copy-invite type="button">Копировать приглашение</button>',
    group.isOrganizer && summary.status === 'waiting'
      ? '<button class="button button-quiet button-small" id="change-budget" type="button">Изменить бюджет группы</button>'
      : '',
    group.isOrganizer && summary.status === 'waiting'
      ? '<button class="button button-danger button-small" id="delete-group" type="button">Удалить группу</button>'
      : !group.isOrganizer && summary.status === 'waiting'
        ? '<button class="button button-danger button-small" id="leave-group" type="button">Выйти из группы</button>'
        : ''
  ].filter(Boolean).join('');

  return `<section class="group-header">
    <div>
      <p class="eyebrow">Ваша группа · ${role}</p>
      <h1>${escapeHtml(group.name)}</h1>
      <p>Обмен ${formatDate(group.giftExchangeDate)} · бюджет ${escapeHtml(group.budget)} ₸</p>
    </div>
    <div class="button-row">
      <details class="group-menu">
        <summary class="button button-quiet button-small">Меню группы</summary>
        <div class="group-menu-actions">${menuActions}</div>
      </details>
      ${drawButton}
    </div>
  </section>`;
}

function renderMemberPanel(group, members, memberOptions) {
  const canEditExclusions = group.isOrganizer && group.summary?.status === 'waiting';
  const memberRows = members.map(groupMember => `
    <div class="member">
      <span class="avatar">${escapeHtml(initials(groupMember.displayName))}</span>
      <span>${escapeHtml(groupMember.displayName)}</span>
      ${groupMember.isOrganizer ? '<span class="member-meta">организатор</span>' : ''}
    </div>`).join('');

  const exclusionRows = (group.exclusions || []).map(exclusion => `
    <div class="exclusion-row">
      <span>${escapeHtml(exclusion.giver)} → ${escapeHtml(exclusion.recipient)}</span>
      <button class="remove-item" data-remove-exclusion="${escapeHtml(exclusion.id)}" aria-label="Удалить исключение">×</button>
    </div>`).join('');

  const exclusionSettings = canEditExclusions ? `
    <div class="divider"></div>
    <h3 class="section-subtitle">Исключения жеребьёвки</h3>
    <div class="wishlist-list">${exclusionRows || '<p class="muted small-copy">Исключений пока нет.</p>'}</div>
    ${members.length < 2 ? '<p class="muted small-copy">Чтобы добавить ограничение, в группе должны быть хотя бы два участника.</p>' : `<form id="exclusion-form" class="stack exclusion-form">
      <div class="field-grid">
        <label>Даритель<select name="giverId" required>${memberOptions}</select></label>
        <label>Получатель<select name="recipientId" required>${memberOptions}</select></label>
      </div>
      <button class="button button-quiet button-small" type="submit">Добавить исключение</button>
    </form>`}` : '';

  return `<section class="panel">
    <div class="panel-title"><h2>Участники</h2><span class="role">${members.length}</span></div>
    <div class="member-list">${memberRows}</div>
    ${exclusionSettings}
  </section>`;
}

function renderGroupSettingsPanel(group, summary) {
  if (!group.isOrganizer || summary.status !== 'waiting') return '';

  return `<section class="panel">
    <div class="panel-title"><h2>Настройки группы</h2></div>
    <form id="group-settings" class="stack">
      <label>Название<input name="name" maxlength="100" required value="${escapeHtml(group.name)}"></label>
      <div class="field-grid">
        <label>Бюджет, ₸<input name="budget" type="number" min="0" step="100" required value="${escapeHtml(group.budget)}"></label>
        <label>Дата жеребьёвки<input name="drawDate" type="date" required value="${dateInput(group.drawDate)}"></label>
        <label>Дата вручения<input name="giftExchangeDate" type="date" required value="${dateInput(group.giftExchangeDate)}"></label>
      </div>
      <button class="button button-primary button-small" type="submit">Сохранить настройки</button>
    </form>
  </section>`;
}

function renderWishlistPanel() {
  return `<section class="panel">
    <div class="panel-title"><h2>Мой вишлист</h2></div>
    <form id="wishlist-form" class="stack">
      <div id="wishlist-items"></div>
      <button type="button" class="button button-quiet button-small" id="add-wishlist">＋ Добавить пожелание</button>
      <label>Что точно не дарить<textarea name="doNotGift" maxlength="1000" placeholder="Например: сладости, ароматические свечи"></textarea></label>
      <button class="button button-primary" type="submit">Сохранить вишлист</button>
    </form>
  </section>`;
}

function renderProgressPanel(group) {
  if (!group.isOrganizer) return '';

  return `<section class="panel">
    <div class="panel-title"><h2>Прогресс обмена</h2><span class="eyebrow">Без имён и пар</span></div>
    <div id="progress-panel" class="muted small-copy">Загружаем…</div>
  </section>`;
}

function renderRevealPanel(group) {
  const canRevealPairs = group.pairsRevealed || new Date(group.giftExchangeDate).getTime() <= Date.now();
  const revealButton = group.isOrganizer && canRevealPairs ? `
    <div class="divider"></div>
    <button id="reveal-toggle" class="button button-quiet button-small">${group.pairsRevealed ? 'Скрыть пары' : 'Открыть пары для всех'}</button>` : '';

  return `<section class="panel">
    <div class="panel-title"><h2>Раскрытие пар</h2></div>
    <div id="reveal-panel" class="muted small-copy">Загрузка списка пар…</div>
    ${revealButton}
  </section>`;
}

function renderRecipientCard(summary) {
  const recipientMessage = summary.status === 'waiting'
    ? 'Получатель появится после жеребьёвки.'
    : 'Загружаем карточку получателя…';

  return `<div id="recipient-panel" class="recipient-card">
    <span class="recipient-gift">🎁</span>
    <p class="eyebrow">Ваш секретный получатель</p>
    <div class="muted small-copy">${recipientMessage}</div>
  </div>`;
}

function renderGiftStatusPanel(summary) {
  if (summary.status === 'waiting') return '';

  return `<section class="panel">
    <div class="panel-title"><h2>Мой подарок</h2></div>
    <p class="muted small-copy">Обновите статус, когда купите или получите подарок.</p>
    <div class="button-row">
      <button id="purchased" class="button button-quiet button-small">Подарок куплен</button>
      <button id="received" class="button button-primary button-small">Подарок получен</button>
    </div>
  </section>`;
}

function renderInviteCodePanel(group) {
  if (!group.isOrganizer) return '';

  const localhostQrHint = ['localhost', '127.0.0.1', '[::1]'].includes(location.hostname)
    ? '<p class="muted small-copy">Для сканирования телефоном откройте сайт по IP-адресу компьютера в локальной сети или по опубликованному домену. Адрес localhost доступен только на этом компьютере.</p>'
    : '';

  return `<section class="panel">
    <p class="eyebrow">Код группы</p>
    <p class="invite-code">${escapeHtml(group.inviteCode)}</p>
    <p class="muted small-copy">Пришлите участникам код или ссылку-приглашение.</p>
    ${localhostQrHint}
    <div class="invite-qr-wrap">
      <img id="invite-qr" class="invite-qr" alt="QR-код для приглашения в группу" width="220" height="220">
      <span id="invite-qr-status" class="muted small-copy">Создаём QR-код…</span>
    </div>
    <button id="copy-invite" class="button button-quiet button-small" type="button">Скопировать ссылку</button>
  </section>`;
}

function renderGroup() {
  releaseInviteQr();
  const group = activeGroup;
  const summary = group.summary || {};
  const inviteUrl = `${location.origin}/?invite=${encodeURIComponent(group.inviteCode)}`;
  const members = group.members || [];
  const memberOptions = members.map(groupMember => `
    <option value="${escapeHtml(groupMember.id)}">${escapeHtml(groupMember.displayName)}</option>`).join('');
  app.innerHTML = `
    <button class="back-link" id="home">← Все группы</button>
    ${renderGroupHeader(group, summary)}
    <section class="notice">Пары участников скрыты от организатора и других участников. Каждый видит только своего получателя.</section>
    <div class="group-layout">
      <div>
        ${renderMemberPanel(group, members, memberOptions)}
        ${renderGroupSettingsPanel(group, summary)}
        ${renderWishlistPanel()}
        ${renderProgressPanel(group)}
        ${renderRevealPanel(group)}
      </div>
      <aside>
        ${renderRecipientCard(summary)}
        ${renderGiftStatusPanel(summary)}
        ${renderInviteCodePanel(group)}
      </aside>
    </div>`;

  app.querySelector('#home').addEventListener('click', () => { history.replaceState(null, '', '/'); renderHome(); });
  app.querySelectorAll('[data-copy-invite], #copy-invite').forEach(button => button.addEventListener('click', async () => {
    try { await navigator.clipboard.writeText(inviteUrl); toast('Ссылка скопирована.'); }
    catch { toast(`Ссылка-приглашение: ${inviteUrl}`); }
  }));
  const inviteQr = app.querySelector('#invite-qr');
  if (inviteQr) {
    api.inviteQr(group.id, inviteUrl).then(image => {
      if (!inviteQr.isConnected) return;
      inviteQrObjectUrl = URL.createObjectURL(image);
      inviteQr.src = inviteQrObjectUrl;
      app.querySelector('#invite-qr-status').remove();
    }).catch(error => {
      if (!inviteQr.isConnected) return;
      inviteQr.remove();
      const status = app.querySelector('#invite-qr-status');
      status.textContent = `Не удалось создать QR-код: ${error.message}`;
      status.classList.add('invite-qr-error');
    });
  }
  app.querySelector('#change-budget')?.addEventListener('click', () => {
    const budgetField = app.querySelector('#group-settings input[name="budget"]');
    budgetField?.scrollIntoView({ behavior: 'smooth', block: 'center' });
    budgetField?.focus();
  });
  app.querySelector('#leave-group')?.addEventListener('click', async event => {
    if (!confirm('Выйти из группы? После жеребьёвки выйти будет нельзя.')) return;
    try {
      await runButtonAction(event.currentTarget, async () => {
        await api.leaveGroup(group.id);
        toast('Вы вышли из группы.');
        history.replaceState(null, '', '/');
        await loadHome();
      });
    } catch (error) { showError(error); }
  });
  app.querySelector('#draw')?.addEventListener('click', async event => {
    if (!confirm('Провести жеребьёвку? После неё список участников и исключения нельзя будет менять.')) return;
    try {
      await runButtonAction(event.currentTarget, async () => {
        await api.draw(group.id);
        toast('Жеребьёвка проведена!');
        await openGroup(group.id);
      });
    }
    catch (error) { showError(error); }
  });
  const exclusionForm = app.querySelector('#exclusion-form');
  if (exclusionForm) {
    const giverSelect = exclusionForm.elements.giverId;
    const recipientSelect = exclusionForm.elements.recipientId;
    const keepParticipantsDifferent = (changedSelect, otherSelect) => {
      for (const option of otherSelect.options) {
        option.disabled = option.value === changedSelect.value;
      }

      if (otherSelect.value === changedSelect.value) {
        otherSelect.value = [...otherSelect.options].find(option => !option.disabled)?.value || '';
      }
    };

    giverSelect.addEventListener('change', () => keepParticipantsDifferent(giverSelect, recipientSelect));
    recipientSelect.addEventListener('change', () => keepParticipantsDifferent(recipientSelect, giverSelect));
    keepParticipantsDifferent(giverSelect, recipientSelect);
  }
  exclusionForm?.addEventListener('submit', async event => {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    try {
      const submitButton = event.currentTarget.querySelector('button[type="submit"]');
      await runButtonAction(submitButton, async () => {
        await api.exclusion(group.id, { giverId: form.get('giverId'), recipientId: form.get('recipientId') });
        toast('Исключение сохранено.');
        await openGroup(group.id);
      });
    }
    catch (error) { showError(error); }
  });
  app.querySelectorAll('[data-remove-exclusion]').forEach(button => button.addEventListener('click', async event => {
    try {
      await runButtonAction(event.currentTarget, async () => {
        await api.removeExclusion(group.id, event.currentTarget.dataset.removeExclusion);
        toast('Исключение удалено.');
        await openGroup(group.id);
      });
    }
    catch (error) { showError(error); }
  }));
  app.querySelector('#group-settings')?.addEventListener('submit', async event => {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    try {
      const submitButton = event.currentTarget.querySelector('button[type="submit"]');
      await runButtonAction(submitButton, async () => {
        await api.updateGroup(group.id, { name: form.get('name'), budget: Number(form.get('budget')), drawDate: new Date(`${form.get('drawDate')}T12:00:00`).toISOString(), giftExchangeDate: new Date(`${form.get('giftExchangeDate')}T12:00:00`).toISOString() });
        toast('Настройки группы сохранены.');
        await openGroup(group.id);
      });
    } catch (error) { showError(error); }
  });
  app.querySelector('#delete-group')?.addEventListener('click', async event => {
    if (!confirm('Удалить группу? Это действие нельзя отменить.')) return;
    try {
      await runButtonAction(event.currentTarget, async () => {
        await api.deleteGroup(group.id);
        toast('Группа удалена.');
        history.replaceState(null, '', '/');
        await loadHome();
      });
    } catch (error) { showError(error); }
  });
  setupWishlist();
  app.querySelector('#purchased')?.addEventListener('click', event => updateGiftStatus(
    event.currentTarget,
    () => api.purchased(group.id),
    'Статус «подарок куплен» сохранён.'
  ));
  app.querySelector('#received')?.addEventListener('click', event => updateGiftStatus(
    event.currentTarget,
    () => api.received(group.id),
    'Здорово, подарок получен!'
  ));
  app.querySelector('#reveal-toggle')?.addEventListener('click', async () => {
    const button = app.querySelector('#reveal-toggle');
    try {
      await runButtonAction(button, async () => {
        await api.setRevealed(group.id, !group.pairsRevealed);
        toast('Настройка раскрытия обновлена.');
        await openGroup(group.id);
      });
    }
    catch (error) { showError(error); }
  });
  loadRecipient();
  if (group.isOrganizer) loadProgress();
  loadReveal();
}

function setupWishlist() {
  const list = app.querySelector('#wishlist-items');
  const wishlistForm = app.querySelector('#wishlist-form');
  const setFormDisabled = disabled => {
    wishlistForm.querySelectorAll('input, textarea, button').forEach(control => {
      control.disabled = disabled;
    });
  };
  const addWishlistItem = (wishlistItem = {}) => {
    const wishlistRow = document.createElement('div');
    wishlistRow.className = 'wishlist-row';
    wishlistRow.innerHTML = '<label>Пожелание<input name="itemName" maxlength="140" placeholder="Например, книга"></label><label>Ссылка<input name="itemUrl" type="url" placeholder="https://"></label><label>Размеры<input name="itemSizes" maxlength="100" placeholder="Размер, цвет"></label><label>Комментарий<input name="itemComment" maxlength="300" placeholder="Издание или детали"></label><button type="button" class="remove-item" aria-label="Удалить пожелание">×</button>';
    wishlistRow.querySelector('[name="itemName"]').value = wishlistItem.name || '';
    wishlistRow.querySelector('[name="itemUrl"]').value = wishlistItem.url || '';
    wishlistRow.querySelector('[name="itemSizes"]').value = wishlistItem.sizes || '';
    wishlistRow.querySelector('[name="itemComment"]').value = wishlistItem.comment || '';
    wishlistRow.querySelector('.remove-item').addEventListener('click', () => wishlistRow.remove());
    list.append(wishlistRow);
  };
  setFormDisabled(true);
  list.textContent = 'Загружаем вишлист…';
  app.querySelector('#add-wishlist').addEventListener('click', () => addWishlistItem());
  api.getWishlist(activeGroup.id).then(savedWishlist => {
    list.replaceChildren();
    if (savedWishlist.items.length) savedWishlist.items.forEach(addWishlistItem);
    else addWishlistItem();
    wishlistForm.elements.doNotGift.value = savedWishlist.doNotGift || '';
    setFormDisabled(false);
  }).catch(error => {
    list.innerHTML = `<p class="muted small-copy">Не удалось загрузить вишлист: ${escapeHtml(error.message)}</p>`;
  });
  wishlistForm.addEventListener('submit', async event => {
    event.preventDefault();
    const wishlistRows = [...list.querySelectorAll('.wishlist-row')];
    const wishlistItems = wishlistRows.map(wishlistRow => ({ name: wishlistRow.querySelector('[name="itemName"]').value.trim(), url: wishlistRow.querySelector('[name="itemUrl"]').value.trim() || null, comment: wishlistRow.querySelector('[name="itemComment"]').value.trim() || null, sizes: wishlistRow.querySelector('[name="itemSizes"]').value.trim() || null })).filter(wishlistItem => wishlistItem.name);
    const doNotGift = event.currentTarget.elements.doNotGift.value;
    try {
      const submitButton = event.currentTarget.querySelector('button[type="submit"]');
      await runButtonAction(submitButton, async () => {
        await api.wishlist(activeGroup.id, { doNotGift, items: wishlistItems });
        toast('Вишлист сохранён.');
      });
    }
    catch (error) { showError(error); }
  });
}

async function updateGiftStatus(button, operation, message) {
  try {
    await runButtonAction(button, async () => {
      await operation();
      toast(message);
    });
  }
  catch (error) { showError(error); }
}

async function loadRecipient() {
  const panel = app.querySelector('#recipient-panel');
  if (activeGroup.summary?.status === 'waiting') return;
  try {
    const recipient = await api.recipient(activeGroup.id);
    panel.innerHTML = `<span class="recipient-gift">🎁</span><p class="eyebrow">Ваш секретный получатель</p><h2>${escapeHtml(recipient.displayName)}</h2>${recipient.avatarUrl ? `<img src="${escapeHtml(recipient.avatarUrl)}" alt="" width="52" height="52" class="recipient-avatar">` : ''}
      ${recipient.doNotGift ? `<div class="divider"></div><p><strong>Не дарить:</strong> ${escapeHtml(recipient.doNotGift)}</p>` : ''}<div class="divider"></div><p class="eyebrow">Вишлист</p><div class="wishlist-list">${recipient.wishlist.length ? recipient.wishlist.map(renderWishlistItem).join('') : '<span class="muted small-copy">Пока без пожеланий.</span>'}</div>`;
  } catch (error) { panel.innerHTML = `<span class="recipient-gift">🎁</span><p class="eyebrow">Ваш секретный получатель</p><p class="muted small-copy">${escapeHtml(error.message)}</p>`; }
}

async function loadProgress() {
  const panel = app.querySelector('#progress-panel');
  try {
    const progress = await api.progress(activeGroup.id);
    const bought = progress.total ? Math.round(progress.purchased / progress.total * 100) : 0;
    const received = progress.total ? Math.round(progress.received / progress.total * 100) : 0;
    panel.innerHTML = `<div class="progress-label"><span>Подарки куплены</span><span>${progress.purchased} / ${progress.total}</span></div><div class="progress-track"><div class="progress-fill" style="width:${bought}%"></div></div><div class="progress-label progress-label-spaced"><span>Подарки получены</span><span>${progress.received} / ${progress.total}</span></div><div class="progress-track"><div class="progress-fill" style="width:${received}%"></div></div>`;
  } catch (error) { panel.textContent = error.message; }
}

async function loadReveal() {
  const panel = app.querySelector('#reveal-panel');
  try {
    const revealedPairs = await api.reveal(activeGroup.id);
    panel.innerHTML = revealedPairs.length ? revealedPairs.map(revealedPair => `<div class="reveal-row"><span>${escapeHtml(revealedPair.giver)}</span><span>→</span><strong>${escapeHtml(revealedPair.recipient)}</strong></div>`).join('') : 'Пары появятся после жеребьёвки.';
  } catch (error) { panel.textContent = error.message; }
}

document.querySelector('#settings-open').addEventListener('click', () => {
  const form = document.querySelector('#settings-form');
  const settings = connectionSettings();
  form.elements.baseUrl.value = settings.baseUrl;
  form.elements.token.value = settings.token;
  settingsDialog.showModal();
});
document.querySelector('#profile-open').addEventListener('click', async event => {
  try {
    await runButtonAction(event.currentTarget, async () => openProfile(await api.me()));
  } catch (error) { showError(error); }
});
document.querySelector('#logout').addEventListener('click', () => {
  saveConnection(connectionSettings().baseUrl, '');
  renderAuth('Вы вышли из аккаунта.');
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
