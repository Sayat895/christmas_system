import { ACCESS_TOKEN_STORAGE_KEY, clearAccessToken, loadSession, santaApi, saveSession } from './api.js';
import {
  closeActiveDatePicker,
  renderDatePickerField,
  setupDatePickerDelegation,
  validateFormDatePickers
} from './date-picker.js';
import {
  openJoinGroupDialog,
  openNotificationsDialog,
  openProfileDialog
} from './dialogs.js';
import {
  bindAvatarFallbacks,
  escapeHtml,
  formatBudget,
  formatGroupCountLabel,
  formatRuDate,
  getInitial,
  isLoopbackHost,
  parseSafeHttpUrl,
  runWithBusyButton,
  showErrorToast,
  showToast,
  toDateKey,
  toUtcNoonIso,
  todayDateKey
} from './ui.js';

const INVITE_BASE_STORAGE_KEY = 'santa.inviteBaseUrl';

const appRoot = document.querySelector('#app');
const settingsDialog = document.querySelector('#settings-dialog');

const appState = {
  currentUser: null,
  groups: [],
  activeGroup: null,
  chatConversations: [],
  activeChatConversation: null,
  inviteBaseUrl: resolveInitialInviteBaseUrl(),
  inviteQrObjectUrl: null,
  inviteQrRequestId: 0
};

function resolveInitialInviteBaseUrl() {
  const savedUrl = parseSafeHttpUrl(localStorage.getItem(INVITE_BASE_STORAGE_KEY) || '');
  if (!savedUrl) return window.location.origin;

  const savedHost = new URL(savedUrl).hostname;
  if (isLoopbackHost(savedHost) && !isLoopbackHost(window.location.hostname)) {
    localStorage.removeItem(INVITE_BASE_STORAGE_KEY);
    return window.location.origin;
  }

  return new URL(savedUrl).origin;
}

function releaseInviteQrUrl() {
  appState.inviteQrRequestId += 1;
  if (appState.inviteQrObjectUrl) {
    URL.revokeObjectURL(appState.inviteQrObjectUrl);
    appState.inviteQrObjectUrl = null;
  }
}

function setAuthenticatedNavigation(isSignedIn) {
  document.querySelector('#notifications-open').hidden = !isSignedIn;
  document.querySelector('#profile-open').hidden = !isSignedIn;
  document.querySelector('#logout').hidden = !isSignedIn;
}

function renderLoading(message = 'Загружаем…') {
  closeActiveDatePicker();
  appRoot.innerHTML = `<div class="loading-card"><span class="spinner"></span><p>${escapeHtml(message)}</p></div>`;
}

function getGroupStatusBadge(status) {
  if (status === 'waiting') return ['Ждём жеребьёвку', 'waiting'];
  if (status === 'completed') return ['Обмен завершён', ''];
  return ['Жеребьёвка прошла', ''];
}

function buildInviteUrl(baseUrl, inviteCode) {
  const safeUrl = parseSafeHttpUrl(baseUrl);
  if (!safeUrl || !inviteCode) return '';

  const inviteUrl = new URL(safeUrl);
  inviteUrl.pathname = '/';
  inviteUrl.search = '';
  inviteUrl.hash = '';
  inviteUrl.searchParams.set('invite', inviteCode);
  return inviteUrl.href;
}

async function copyTextToClipboard(text, successMessage, fallbackPrefix) {
  try {
    await navigator.clipboard.writeText(text);
    showToast(successMessage);
  } catch {
    showToast(`${fallbackPrefix}: ${text}`);
  }
}

async function refreshNotificationBadge() {
  if (!loadSession().token) return;
  const unreadCount = await santaApi.getUnreadNotificationCount();
  const badge = document.querySelector('#notification-count');
  badge.textContent = unreadCount > 99 ? '99+' : String(unreadCount);
  badge.hidden = unreadCount === 0;
  document.querySelector('#notifications-open').setAttribute(
    'aria-label',
    unreadCount ? `Уведомления, непрочитанных: ${unreadCount}` : 'Уведомления'
  );
}

function renderWishlistCard(item) {
  const safeUrl = parseSafeHttpUrl(item.url || '');
  const commentHtml = item.comment ? `<p>${escapeHtml(item.comment)}</p>` : '';
  const sizesHtml = item.sizes ? `<p><span>Размер или детали:</span> ${escapeHtml(item.sizes)}</p>` : '';
  const linkHtml = safeUrl
    ? `<a href="${escapeHtml(safeUrl)}" target="_blank" rel="noopener noreferrer">Открыть ссылку ↗</a>`
    : '';

  return `<article class="wishlist-item-card">
    <h3>${escapeHtml(item.name)}</h3>
    ${commentHtml}${sizesHtml}${linkHtml}
  </article>`;
}

function renderWishlistSummary(wishlist) {
  const items = wishlist.items || [];
  const listMarkup = items.length
    ? `<div class="wishlist-list">${items.map(renderWishlistCard).join('')}</div>`
    : '<p class="wishlist-empty">Пока нет пожеланий. Нажмите «Добавить пожелания», чтобы заполнить вишлист.</p>';
  const avoidMarkup = wishlist.doNotGift
    ? `<div class="wishlist-avoid"><span>Пожалуйста, не дарите</span><p>${escapeHtml(wishlist.doNotGift)}</p></div>`
    : '';

  return `${listMarkup}${avoidMarkup}`;
}

function renderAuthScreen(initialError = '') {
  releaseInviteQrUrl();
  closeActiveDatePicker();
  appState.currentUser = null;
  appState.activeGroup = null;
  setAuthenticatedNavigation(false);

  const pendingInviteCode = new URLSearchParams(window.location.search).get('invite');
  const inviteNotice = pendingInviteCode
    ? '<p class="notice auth-invite-notice">Вас пригласили в группу Тайного Санты. Войдите или создайте аккаунт, чтобы присоединиться.</p>'
    : '';

  appRoot.innerHTML = `<section class="auth-card panel stack">
    <p class="eyebrow">Добро пожаловать</p>
    <h1 id="auth-title">Войти в Тайного Санту</h1>
    <p class="muted">Войдите или создайте аккаунт, чтобы открыть свои группы.</p>
    ${inviteNotice}
    <form id="auth-form" class="stack">
      <label id="auth-name-label" hidden>Ваше имя<input name="displayName" minlength="2" maxlength="80" autocomplete="name"></label>
      <label>Email<input name="email" type="email" required maxlength="254" autocomplete="email" placeholder="name@example.com"></label>
      <label>Пароль<input name="password" type="password" required minlength="10" maxlength="128" autocomplete="current-password"></label>
      <p id="auth-error" class="auth-error" role="alert">${escapeHtml(initialError)}</p>
      <button class="button button-primary" id="auth-submit" type="submit">Войти</button>
    </form>
    <button class="auth-switch" id="auth-switch" type="button">Нет аккаунта? Зарегистрироваться</button>
    <div id="auth-telegram-section" class="auth-telegram-box" hidden></div>
  </section>`;

  santaApi.getTelegramBotInfo().then(info => {
    const safeBotUrl = parseSafeHttpUrl(info?.botUrl || '');
    const telegramBox = appRoot.querySelector('#auth-telegram-section');
    if (!safeBotUrl || !telegramBox || !telegramBox.isConnected) return;

    telegramBox.innerHTML = `
      <div class="divider"></div>
      <a class="button button-quiet" href="${escapeHtml(safeBotUrl)}" target="_blank" rel="noopener noreferrer">Войти через Telegram-бота ↗</a>
      <p class="muted small-copy">Отправьте боту <code>/start</code> или <code>/login</code>, чтобы получить одноразовую ссылку входа.</p>`;
    telegramBox.hidden = false;
  }).catch(() => {});

  const form = appRoot.querySelector('#auth-form');
  const nameLabel = appRoot.querySelector('#auth-name-label');
  const emailInput = form.elements.email;
  const passwordInput = form.elements.password;
  const titleElement = appRoot.querySelector('#auth-title');
  const submitButton = appRoot.querySelector('#auth-submit');
  const switchButton = appRoot.querySelector('#auth-switch');
  const errorElement = appRoot.querySelector('#auth-error');
  let isRegisterMode = false;

  const syncEmailValidity = () => {
    emailInput.setCustomValidity(emailInput.validity.typeMismatch ? 'Введите email в формате name@example.com.' : '');
  };

  emailInput.addEventListener('input', syncEmailValidity);
  emailInput.addEventListener('blur', () => {
    emailInput.value = emailInput.value.trim();
    syncEmailValidity();
  });
  emailInput.addEventListener('invalid', () => {
    if (emailInput.validity.typeMismatch) {
      errorElement.textContent = 'Проверьте email: нужен формат name@example.com.';
    }
  });

  switchButton.addEventListener('click', () => {
    isRegisterMode = !isRegisterMode;
    nameLabel.hidden = !isRegisterMode;
    nameLabel.querySelector('input').required = isRegisterMode;
    passwordInput.autocomplete = isRegisterMode ? 'new-password' : 'current-password';
    titleElement.textContent = isRegisterMode ? 'Создать аккаунт' : 'Войти в Тайного Санту';
    submitButton.textContent = isRegisterMode ? 'Зарегистрироваться' : 'Войти';
    switchButton.textContent = isRegisterMode ? 'Уже есть аккаунт? Войти' : 'Нет аккаунта? Зарегистрироваться';
    errorElement.textContent = '';
  });

  form.addEventListener('submit', async event => {
    event.preventDefault();
    emailInput.value = emailInput.value.trim();
    syncEmailValidity();
    errorElement.textContent = '';

    const formData = new FormData(form);
    const payload = {
      email: String(formData.get('email')).trim(),
      password: String(formData.get('password'))
    };
    if (isRegisterMode) {
      payload.displayName = String(formData.get('displayName')).trim();
    }

    try {
      await runWithBusyButton(submitButton, async () => {
        const authResult = isRegisterMode
          ? await santaApi.register(payload)
          : await santaApi.login(payload);
        appState.currentUser = authResult.user;
        saveSession(loadSession().baseUrl, authResult.accessToken);
        await loadWorkspace();
      });
    } catch (error) {
      errorElement.textContent = error.message;
    }
  });
}

async function loadWorkspace() {
  releaseInviteQrUrl();

  const currentUrl = new URL(window.location.href);
  const telegramLoginCode = currentUrl.searchParams.get('tg_login');
  if (telegramLoginCode) {
    currentUrl.searchParams.delete('tg_login');
    window.history.replaceState(null, '', currentUrl.pathname + currentUrl.search);
    renderLoading('Входим через Telegram…');
    try {
      const authResult = await santaApi.exchangeTelegramWebLogin(telegramLoginCode);
      appState.currentUser = authResult.user;
      saveSession(loadSession().baseUrl, authResult.accessToken);
      showToast(`Добро пожаловать, ${authResult.user.displayName}!`);
    } catch (error) {
      renderAuthScreen(error.message);
      return;
    }
  }

  if (!loadSession().token) {
    renderAuthScreen();
    return;
  }

  setAuthenticatedNavigation(true);
  renderLoading('Загружаем ваши группы…');

  refreshNotificationBadge().catch(error => {
    if (error.status !== 401) {
      showErrorToast(new Error(`Уведомления не загрузились: ${error.message}`));
    }
  });

  try {
    const [groups, profile] = await Promise.all([
      santaApi.listGroups(),
      santaApi.getProfile().catch(() => null)
    ]);
    appState.groups = groups;
    if (profile) appState.currentUser = profile;

    const queryParams = new URLSearchParams(window.location.search);
    const inviteCode = queryParams.get('invite');
    const requestedGroupId = queryParams.get('group');

    if (requestedGroupId && !inviteCode && groups.some(group => group.id === requestedGroupId)) {
      await openGroupWorkspace(requestedGroupId);
      return;
    }

    renderHomeScreen();
    if (inviteCode) {
      promptJoinGroup(inviteCode);
    }
  } catch (error) {
    if (error.status === 401) {
      clearAccessToken();
      renderAuthScreen(error.message);
      return;
    }

    renderConnectionErrorScreen(error.message);
  }
}

function renderConnectionErrorScreen(errorMessage) {
  appRoot.innerHTML = `<section class="connection-state">
    <div class="connection-copy">
      <p class="eyebrow">Тайный Санта</p>
      <h1>Не удалось загрузить ваши группы.</h1>
      <p>${escapeHtml(errorMessage)}</p>
      <div class="button-row">
        <button class="button button-primary" id="settings-from-error" type="button">Настройки подключения</button>
        <button class="button button-light" id="retry-workspace" type="button">Попробовать снова</button>
      </div>
    </div>
    <div class="connection-scene" aria-hidden="true">
      <div class="scene-star">✦</div>
      <div class="scene-tree"></div>
      <div class="scene-gift">🎁</div>
    </div>
  </section>`;

  appRoot.querySelector('#retry-workspace').addEventListener('click', loadWorkspace);
  appRoot.querySelector('#settings-from-error').addEventListener('click', () => {
    document.querySelector('#settings-open').click();
  });
}

function promptJoinGroup(initialInviteCode = '') {
  openJoinGroupDialog({
    initialInviteCode,
    defaultDisplayName: appState.currentUser?.displayName || '',
    onJoined: async groupId => {
      window.history.replaceState(null, '', '/');
      await openGroupWorkspace(groupId);
    }
  });
}

function renderHomeScreen() {
  releaseInviteQrUrl();
  closeActiveDatePicker();
  appState.activeGroup = null;

  const cardsMarkup = appState.groups.map(group => {
    const [statusText, statusClass] = getGroupStatusBadge(group.status);
    return `<button class="group-card" type="button" data-group-id="${escapeHtml(group.id)}" aria-label="Открыть группу ${escapeHtml(group.name)}">
      <div class="card-top">
        <span class="eyebrow">Обмен подарками</span>
        <span class="status ${statusClass}">${statusText}</span>
      </div>
      <h3>${escapeHtml(group.name)}</h3>
      <p>Бюджет до ${escapeHtml(formatBudget(group.budget))} ₸</p>
      <div class="card-bottom">
        <span class="role">${group.isOrganizer ? 'Организатор' : 'Участник'}</span>
        <span class="role">${escapeHtml(formatRuDate(group.giftExchangeDate))}</span>
      </div>
    </button>`;
  }).join('');

  const groupsSectionMarkup = appState.groups.length
    ? `<div class="group-grid">${cardsMarkup}</div>`
    : `<section class="empty-state">
        <div class="empty-icon">❄</div>
        <h3>Здесь пока тихо</h3>
        <p>Создайте первую группу или присоединитесь к обмену по приглашению.</p>
        <div class="button-row button-row-centered">
          <button class="button button-primary" id="empty-create" type="button">Создать группу</button>
          <button class="button button-quiet" id="empty-join" type="button">Ввести код</button>
        </div>
      </section>`;

  appRoot.innerHTML = `<section class="hero">
      <div class="hero-copy">
        <p class="eyebrow">Тайный Санта · сезон 2026</p>
        <h1>Соберите свою компанию<br>для Тайного Санты.</h1>
        <p>Укажите бюджет и дату обмена, отправьте друзьям приглашение. После жеребьёвки каждый увидит только своего получателя.</p>
      </div>
      <div class="holiday-scene" aria-hidden="true">
        <div class="hero-tree">
          <span class="tree-star">✦</span>
          <i class="tree-bauble bauble-one"></i>
          <i class="tree-bauble bauble-two"></i>
          <i class="tree-bauble bauble-three"></i>
        </div>
        <div class="hero-gift">🎁</div>
        <span class="hero-sparkle sparkle-one">✦</span>
        <span class="hero-sparkle sparkle-two">✳</span>
      </div>
      <div class="button-row">
        <button class="button button-primary" id="create-open" type="button">＋ Создать группу</button>
        <button class="button button-quiet" id="join-open" type="button">Вступить по коду</button>
      </div>
    </section>
    <div class="toolbar">
      <h2>Ваши группы</h2>
      <span class="role">${escapeHtml(formatGroupCountLabel(appState.groups.length))}</span>
    </div>
    ${groupsSectionMarkup}`;

  appRoot.querySelector('#create-open')?.addEventListener('click', renderCreateGroupScreen);
  appRoot.querySelector('#join-open')?.addEventListener('click', () => promptJoinGroup());
  appRoot.querySelector('#empty-create')?.addEventListener('click', renderCreateGroupScreen);
  appRoot.querySelector('#empty-join')?.addEventListener('click', () => promptJoinGroup());
  appRoot.querySelectorAll('[data-group-id]').forEach(card => {
    card.addEventListener('click', () => openGroupWorkspace(card.dataset.groupId));
  });
}

function renderCreateGroupScreen() {
  closeActiveDatePicker();
  const defaultName = appState.currentUser?.displayName || '';
  const minDate = todayDateKey();

  appRoot.innerHTML = `<button class="back-link" id="back-home" type="button">← Все группы</button>
    <section class="hero create-hero">
      <div>
        <p class="eyebrow">Начнём праздник</p>
        <h1>Создать группу</h1>
        <p>Задайте правила обмена и поделитесь приглашением с участниками.</p>
      </div>
    </section>
    <form id="create-group-form" class="panel stack">
      <label>Название группы<input name="name" required maxlength="100" placeholder="Например, Семья Ивановых"></label>
      <div class="field-grid">
        <label>Бюджет подарка, ₸<input name="budget" type="number" min="0" max="99999999" step="any" required placeholder="10000"></label>
        <label>Ваше имя в группе<input name="displayName" required minlength="2" maxlength="80" value="${escapeHtml(defaultName)}" placeholder="Как вас будут видеть"></label>
        <label>Дата жеребьёвки${renderDatePickerField('drawDate', '', minDate)}</label>
        <label>Дата вручения${renderDatePickerField('giftExchangeDate', '', minDate)}</label>
      </div>
      <div class="button-row">
        <button class="button button-primary" type="submit">Создать группу</button>
        <button class="button button-quiet" type="button" id="cancel-create">Отмена</button>
      </div>
    </form>`;

  appRoot.querySelector('#back-home').addEventListener('click', renderHomeScreen);
  appRoot.querySelector('#cancel-create').addEventListener('click', renderHomeScreen);

  appRoot.querySelector('#create-group-form').addEventListener('submit', async event => {
    event.preventDefault();
    const form = event.currentTarget;
    if (!validateFormDatePickers(form)) return;

    const formData = new FormData(form);
    const drawDateKey = String(formData.get('drawDate'));
    const exchangeDateKey = String(formData.get('giftExchangeDate'));
    if (exchangeDateKey < drawDateKey) {
      showToast('Дата вручения не может быть раньше даты жеребьёвки.');
      return;
    }

    const submitButton = form.querySelector('button[type="submit"]');
    try {
      await runWithBusyButton(submitButton, async () => {
        const created = await santaApi.createGroup({
          name: String(formData.get('name')).trim(),
          budget: Number(formData.get('budget')),
          displayName: String(formData.get('displayName')).trim(),
          drawDate: toUtcNoonIso(drawDateKey),
          giftExchangeDate: toUtcNoonIso(exchangeDateKey)
        });
        showToast('Группа создана. Пригласите участников!');
        await openGroupWorkspace(created.id);
      });
    } catch (error) {
      showErrorToast(error);
    }
  });
}

async function openGroupWorkspace(groupId) {
  renderLoading('Открываем вашу группу…');
  try {
    const [details, groups] = await Promise.all([
      santaApi.getGroupDetails(groupId),
      santaApi.listGroups()
    ]);
    appState.groups = groups;
    appState.activeGroup = {
      ...details,
      summary: groups.find(item => item.id === groupId) || { status: 'waiting' }
    };

    const nextUrl = new URL(window.location.href);
    nextUrl.searchParams.set('group', groupId);
    nextUrl.searchParams.delete('invite');
    window.history.replaceState(null, '', nextUrl);

    renderGroupWorkspace();
  } catch (error) {
    window.history.replaceState(null, '', '/');
    showErrorToast(error);
    await loadWorkspace();
  }
}

function renderGroupHeaderMarkup(group, summary) {
  const roleTitle = group.isOrganizer ? 'Организатор' : 'Участник';
  const isWaitingForDraw = summary.status === 'waiting';
  const missingParticipantsCount = Math.max(0, 3 - group.members.length);

  const drawActionMarkup = group.isOrganizer && isWaitingForDraw
    ? `<div class="draw-action">
        <button class="button button-primary button-small" id="run-draw" type="button" ${missingParticipantsCount ? 'disabled aria-describedby="draw-requirement"' : ''}>Провести жеребьёвку</button>
        ${missingParticipantsCount ? `<span class="draw-requirement" id="draw-requirement">Для жеребьёвки нужно 3 участника. Добавьте ещё ${missingParticipantsCount}.</span>` : ''}
      </div>`
    : '';

  const menuButtons = [
    isWaitingForDraw
      ? '<button class="button button-quiet button-small" data-copy-invite type="button">Копировать приглашение</button>'
      : '',
    group.isOrganizer && isWaitingForDraw
      ? '<button class="button button-quiet button-small" id="change-budget" type="button">Изменить бюджет группы</button>'
      : '',
    group.isOrganizer && isWaitingForDraw
      ? '<button class="button button-danger button-small" id="delete-group" type="button">Удалить группу</button>'
      : '',
    !group.isOrganizer && isWaitingForDraw
      ? '<button class="button button-danger button-small" id="leave-group" type="button">Выйти из группы</button>'
      : ''
  ].filter(Boolean).join('');

  const menuMarkup = menuButtons
    ? `<details class="group-menu">
        <summary class="button button-quiet button-small">Меню группы</summary>
        <div class="group-menu-actions">${menuButtons}</div>
      </details>`
    : '';

  const actionsMarkup = menuMarkup || drawActionMarkup
    ? `<div class="group-header-actions">${menuMarkup}${drawActionMarkup}</div>`
    : '';

  return `<section class="group-header">
    <div>
      <p class="eyebrow">Ваша группа · ${roleTitle}</p>
      <h1>${escapeHtml(group.name)}</h1>
      <p>Обмен ${escapeHtml(formatRuDate(group.giftExchangeDate))} · бюджет ${escapeHtml(formatBudget(group.budget))} ₸</p>
    </div>
    ${actionsMarkup}
  </section>`;
}

function renderMembersPanelMarkup(group, summary) {
  const members = group.members || [];
  const canEditExclusions = group.isOrganizer && summary.status === 'waiting';

  const memberRows = members.map(member => {
    const safeAvatar = parseSafeHttpUrl(member.avatarUrl || '');
    const initial = escapeHtml(getInitial(member.displayName));
    const avatarInner = safeAvatar
      ? `<img src="${escapeHtml(safeAvatar)}" alt="" loading="lazy" data-avatar-fallback="${initial}">`
      : initial;

    return `<div class="member">
      <span class="avatar">${avatarInner}</span>
      <span>${escapeHtml(member.displayName)}</span>
      ${member.isOrganizer ? '<span class="member-meta">организатор</span>' : ''}
    </div>`;
  }).join('');

  if (!canEditExclusions) {
    return `<section class="panel">
      <div class="panel-title"><h2>Участники</h2><span class="role">${members.length}</span></div>
      <div class="member-list">${memberRows}</div>
    </section>`;
  }

  const memberOptions = members
    .map(member => `<option value="${escapeHtml(member.id)}">${escapeHtml(member.displayName)}</option>`)
    .join('');

  const exclusionRows = (group.exclusions || []).map(exclusion => `
    <div class="exclusion-row">
      <span>${escapeHtml(exclusion.giver)} → ${escapeHtml(exclusion.recipient)}</span>
      <button class="remove-item" type="button" data-remove-exclusion="${escapeHtml(exclusion.id)}" aria-label="Удалить исключение">×</button>
    </div>`).join('');

  const exclusionFormMarkup = members.length < 2
    ? '<p class="muted small-copy">Чтобы добавить ограничение, в группе должны быть хотя бы два участника.</p>'
    : `<form id="exclusion-form" class="stack exclusion-form">
        <div class="field-grid">
          <label>Даритель<select name="giverId" required>${memberOptions}</select></label>
          <label>Получатель<select name="recipientId" required>${memberOptions}</select></label>
        </div>
        <button class="button button-quiet button-small" type="submit">Добавить исключение</button>
      </form>`;

  return `<section class="panel">
    <div class="panel-title"><h2>Участники</h2><span class="role">${members.length}</span></div>
    <div class="member-list">${memberRows}</div>
    <div class="divider"></div>
    <h3 class="section-subtitle">Исключения жеребьёвки</h3>
    <div class="wishlist-list">${exclusionRows || '<p class="muted small-copy">Исключений пока нет.</p>'}</div>
    ${exclusionFormMarkup}
  </section>`;
}

function renderGroupSettingsMarkup(group, summary) {
  if (!group.isOrganizer || summary.status !== 'waiting') return '';

  return `<section class="panel">
    <div class="panel-title"><h2>Настройки группы</h2></div>
    <form id="group-settings-form" class="stack">
      <label>Название<input name="name" maxlength="100" required value="${escapeHtml(group.name)}"></label>
      <div class="field-grid">
        <label>Бюджет, ₸<input name="budget" type="number" min="0" max="99999999" step="any" required value="${escapeHtml(group.budget)}"></label>
        <label>Дата жеребьёвки${renderDatePickerField('drawDate', toDateKey(group.drawDate))}</label>
        <label>Дата вручения${renderDatePickerField('giftExchangeDate', toDateKey(group.giftExchangeDate))}</label>
      </div>
      <button class="button button-primary button-small" type="submit">Сохранить настройки</button>
    </form>
  </section>`;
}

function renderWishlistPanelMarkup() {
  return `<section class="panel">
    <div class="panel-title">
      <div>
        <h2>Мой вишлист</h2>
        <p class="section-subtitle">Его увидит только тот, кому вы выпадете после жеребьёвки.</p>
      </div>
      <button id="wishlist-edit-toggle" class="button button-quiet button-small" type="button" disabled>Изменить</button>
    </div>
    <div id="wishlist-preview" class="wishlist-preview" aria-live="polite">Загружаем ваш вишлист…</div>
    <form id="wishlist-form" class="stack" hidden>
      <div id="wishlist-items" class="stack"></div>
      <button type="button" class="button button-quiet button-small" id="add-wishlist-item">＋ Добавить пожелание</button>
      <label>Что точно не дарить
        <textarea name="doNotGift" maxlength="1000" placeholder="Например: сладости, ароматические свечи"></textarea>
      </label>
      <div class="button-row">
        <button class="button button-primary" type="submit">Сохранить вишлист</button>
        <button class="button button-quiet" id="wishlist-cancel" type="button">Отмена</button>
      </div>
    </form>
  </section>`;
}

function renderChatPanelMarkup(summary) {
  if (summary.status === 'waiting') return '';

  return `<section class="panel" id="chat-panel">
    <div class="panel-title">
      <div>
        <h2>Анонимный чат</h2>
        <p class="section-subtitle">Пишите своему Тайному Санте или получателю, не раскрывая имя.</p>
      </div>
    </div>
    <div id="chat-conversations" class="chat-conversation-list" aria-live="polite">Загружаем переписки…</div>
    <section id="chat-thread" class="chat-thread" hidden>
      <div class="panel-title">
        <h3 id="chat-title"></h3>
        <button class="button button-quiet button-small" id="chat-refresh" type="button">Обновить</button>
      </div>
      <div id="chat-messages" class="chat-message-list" role="log" aria-live="polite"></div>
      <form id="chat-form" class="chat-form">
        <label class="visually-hidden" for="chat-message-input">Сообщение</label>
        <textarea id="chat-message-input" name="text" maxlength="2000" rows="2" required placeholder="Напишите сообщение"></textarea>
        <button class="button button-primary" type="submit">Отправить</button>
      </form>
      <p class="notification-error" id="chat-error" role="alert"></p>
    </section>
  </section>`;
}

function renderProgressPanelMarkup(group) {
  if (!group.isOrganizer) return '';

  return `<section class="panel">
    <div class="panel-title"><h2>Прогресс обмена</h2><span class="eyebrow">Без имён и пар</span></div>
    <div id="progress-panel" class="muted small-copy">Загружаем…</div>
  </section>`;
}

function renderRevealPanelMarkup(group, summary) {
  const isDrawn = summary.status === 'drawn' || summary.status === 'completed';
  const todayUtcKey = new Date().toISOString().slice(0, 10);
  const canToggleReveal = group.isOrganizer
    && isDrawn
    && (group.pairsRevealed || toDateKey(group.giftExchangeDate) <= todayUtcKey);

  const toggleButton = canToggleReveal
    ? `<div class="divider"></div>
       <button id="reveal-toggle" class="button button-quiet button-small" type="button">${group.pairsRevealed ? 'Скрыть пары' : 'Открыть пары для всех'}</button>`
    : '';

  return `<section class="panel">
    <div class="panel-title"><h2>Раскрытие пар</h2></div>
    <div id="reveal-panel" class="muted small-copy">Загрузка списка пар…</div>
    ${toggleButton}
  </section>`;
}

function renderRecipientCardMarkup(summary) {
  const placeholderText = summary.status === 'waiting'
    ? 'Получатель появится после жеребьёвки.'
    : 'Загружаем карточку получателя…';

  return `<section id="recipient-panel" class="recipient-card">
    <span class="recipient-gift" aria-hidden="true">🎁</span>
    <p class="eyebrow">Кому вы дарите</p>
    <div class="muted small-copy">${placeholderText}</div>
  </section>`;
}

function renderGiftStatusPanelMarkup(group, summary) {
  if (summary.status === 'waiting') return '';

  const purchasedLabel = group.giftPurchased ? '✓ Подарок куплен' : 'Подарок куплен';
  const receivedLabel = group.giftReceived ? '✓ Подарок получен' : 'Подарок получен';

  return `<section class="panel">
    <div class="panel-title"><h2>Мой подарок</h2></div>
    <p class="muted small-copy">Отметьте, когда купите подарок своему получателю и когда получите свой.</p>
    <div class="button-row">
      <button id="gift-purchased-btn" class="button ${group.giftPurchased ? 'button-status-done' : 'button-quiet'} button-small" type="button" ${group.giftPurchased ? 'disabled' : ''}>${purchasedLabel}</button>
      <button id="gift-received-btn" class="button ${group.giftReceived ? 'button-status-done' : 'button-primary'} button-small" type="button" ${group.giftReceived ? 'disabled' : ''}>${receivedLabel}</button>
    </div>
  </section>`;
}

function renderInvitePanelMarkup(group) {
  if (!group.isOrganizer) return '';

  const localhostHint = isLoopbackHost(window.location.hostname)
    ? '<p class="invite-help">Адрес localhost открывается только на этом компьютере. Для входа с телефона укажите IPv4-адрес компьютера (команда <code>ipconfig</code>) и убедитесь, что устройства в одной сети.</p>'
    : '';

  return `<section class="panel invite-panel">
    <div class="panel-title"><h2>Приглашение</h2></div>
    <div>
      <p class="eyebrow">Код группы</p>
      <p class="invite-code">${escapeHtml(group.inviteCode)}</p>
      <p class="muted small-copy">Скопируйте ссылку или покажите QR-код участникам.</p>
    </div>
    ${localhostHint}
    <label class="invite-base-field">Адрес сайта для приглашения
      <input id="invite-base-url" type="url" required placeholder="http://192.168.1.25:5019">
    </label>
    <a id="invite-link-preview" class="invite-link-preview" target="_blank" rel="noopener noreferrer"></a>
    <div class="invite-qr-wrap">
      <img id="invite-qr" class="invite-qr" alt="QR-код для приглашения в группу" width="220" height="220" hidden>
      <span id="invite-qr-status" class="muted small-copy">Создаём QR-код…</span>
    </div>
    <button id="copy-invite" class="button button-primary button-small" type="button">Скопировать ссылку</button>
  </section>`;
}

function renderGroupWorkspace() {
  releaseInviteQrUrl();
  closeActiveDatePicker();

  const group = appState.activeGroup;
  const summary = group.summary || { status: 'waiting' };

  appRoot.innerHTML = `
    <button class="back-link" id="back-home" type="button">← Все группы</button>
    ${renderGroupHeaderMarkup(group, summary)}
    <section class="notice">Пары участников скрыты от организатора и других участников. Каждый видит только своего получателя.</section>
    <div class="group-layout">
      <div class="group-main">
        ${renderMembersPanelMarkup(group, summary)}
        ${renderGroupSettingsMarkup(group, summary)}
        ${renderWishlistPanelMarkup()}
        ${renderChatPanelMarkup(summary)}
        ${renderProgressPanelMarkup(group)}
        ${renderRevealPanelMarkup(group, summary)}
      </div>
      <aside class="group-sidebar">
        ${renderRecipientCardMarkup(summary)}
        ${renderGiftStatusPanelMarkup(group, summary)}
        ${renderInvitePanelMarkup(group)}
      </aside>
    </div>`;

  bindAvatarFallbacks(appRoot);
  bindGroupHeaderActions(group);
  setupInviteSection(group);
  setupExclusionsSection(group);
  setupGroupSettingsSection(group);
  setupWishlistSection(group);
  setupChatSection(group);
  setupGiftStatusActions(group);

  loadRecipientCard(group, summary);
  if (group.isOrganizer) loadGiftProgress(group.id);
  loadRevealedPairs(group.id);
}

function bindGroupHeaderActions(group) {
  appRoot.querySelector('#back-home').addEventListener('click', () => {
    window.history.replaceState(null, '', '/');
    renderHomeScreen();
  });

  appRoot.querySelector('#change-budget')?.addEventListener('click', buttonEvent => {
    buttonEvent.currentTarget.closest('details')?.removeAttribute('open');
    const budgetInput = appRoot.querySelector('#group-settings-form input[name="budget"]');
    budgetInput?.scrollIntoView({ behavior: 'smooth', block: 'center' });
    budgetInput?.focus();
  });

  appRoot.querySelector('#leave-group')?.addEventListener('click', async event => {
    event.currentTarget.closest('details')?.removeAttribute('open');
    if (!window.confirm('Выйти из группы? После жеребьёвки выйти будет нельзя.')) return;
    try {
      await runWithBusyButton(event.currentTarget, async () => {
        await santaApi.leaveGroup(group.id);
        showToast('Вы вышли из группы.');
        window.history.replaceState(null, '', '/');
        await loadWorkspace();
      });
    } catch (error) {
      showErrorToast(error);
    }
  });

  appRoot.querySelector('#delete-group')?.addEventListener('click', async event => {
    event.currentTarget.closest('details')?.removeAttribute('open');
    if (!window.confirm('Удалить группу? Это действие нельзя отменить.')) return;
    try {
      await runWithBusyButton(event.currentTarget, async () => {
        await santaApi.deleteGroup(group.id);
        showToast('Группа удалена.');
        window.history.replaceState(null, '', '/');
        await loadWorkspace();
      });
    } catch (error) {
      showErrorToast(error);
    }
  });

  appRoot.querySelector('#run-draw')?.addEventListener('click', async event => {
    if (!window.confirm('Провести жеребьёвку? После неё список участников и исключения нельзя будет менять.')) return;
    try {
      await runWithBusyButton(event.currentTarget, async () => {
        await santaApi.runDraw(group.id);
        showToast('Жеребьёвка проведена!');
        await openGroupWorkspace(group.id);
      });
    } catch (error) {
      showErrorToast(error);
    }
  });

  appRoot.querySelector('#reveal-toggle')?.addEventListener('click', async event => {
    try {
      await runWithBusyButton(event.currentTarget, async () => {
        await santaApi.setPairsRevealed(group.id, !group.pairsRevealed);
        showToast('Настройка раскрытия обновлена.');
        await openGroupWorkspace(group.id);
      });
    } catch (error) {
      showErrorToast(error);
    }
  });
}

function setupInviteSection(group) {
  const baseInput = appRoot.querySelector('#invite-base-url');
  const linkPreview = appRoot.querySelector('#invite-link-preview');

  appRoot.querySelectorAll('[data-copy-invite], #copy-invite').forEach(button => {
    button.addEventListener('click', async () => {
      const candidateBase = baseInput ? baseInput.value.trim() : appState.inviteBaseUrl;
      const inviteLink = buildInviteUrl(candidateBase, group.inviteCode);
      if (!inviteLink) {
        showToast('Сначала укажите корректный адрес сайта.');
        return;
      }

      await copyTextToClipboard(inviteLink, 'Ссылка скопирована.', 'Ссылка-приглашение');
      button.closest('details')?.removeAttribute('open');
    });
  });

  if (!baseInput || !linkPreview) return;

  baseInput.value = appState.inviteBaseUrl;

  const refreshInvitePreviewAndQr = () => {
    const inviteLink = buildInviteUrl(baseInput.value.trim(), group.inviteCode);
    const copyButtons = appRoot.querySelectorAll('#copy-invite, [data-copy-invite]');

    if (!inviteLink) {
      linkPreview.removeAttribute('href');
      linkPreview.textContent = 'Введите полный адрес, начинающийся с http:// или https://';
      linkPreview.classList.add('invite-link-error');
      copyButtons.forEach(button => { button.disabled = true; });
      releaseInviteQrUrl();

      const status = appRoot.querySelector('#invite-qr-status');
      const qrImg = appRoot.querySelector('#invite-qr');
      if (qrImg) qrImg.hidden = true;
      if (status) {
        status.hidden = false;
        status.textContent = 'Укажите корректный адрес, чтобы создать QR-код.';
      }
      return;
    }

    appState.inviteBaseUrl = new URL(inviteLink).origin;
    localStorage.setItem(INVITE_BASE_STORAGE_KEY, appState.inviteBaseUrl);
    baseInput.value = appState.inviteBaseUrl;
    linkPreview.href = inviteLink;
    linkPreview.textContent = inviteLink;
    linkPreview.classList.remove('invite-link-error');
    copyButtons.forEach(button => { button.disabled = false; });
    loadInviteQrImage(group.id, inviteLink);
  };

  baseInput.addEventListener('change', refreshInvitePreviewAndQr);
  baseInput.addEventListener('keydown', event => {
    if (event.key === 'Enter') {
      event.preventDefault();
      refreshInvitePreviewAndQr();
    }
  });

  refreshInvitePreviewAndQr();
}

async function loadInviteQrImage(groupId, inviteUrl) {
  releaseInviteQrUrl();
  const requestId = appState.inviteQrRequestId;
  const qrImage = appRoot.querySelector('#invite-qr');
  const statusLabel = appRoot.querySelector('#invite-qr-status');
  if (!qrImage || !statusLabel) return;

  qrImage.hidden = true;
  statusLabel.hidden = false;
  statusLabel.classList.remove('invite-qr-error');
  statusLabel.textContent = 'Создаём QR-код…';

  try {
    const qrBlob = await santaApi.fetchInviteQr(groupId, inviteUrl);
    if (!qrImage.isConnected || requestId !== appState.inviteQrRequestId) return;

    appState.inviteQrObjectUrl = URL.createObjectURL(qrBlob);
    qrImage.src = appState.inviteQrObjectUrl;
    qrImage.hidden = false;
    statusLabel.hidden = true;
  } catch (error) {
    if (!qrImage.isConnected || requestId !== appState.inviteQrRequestId) return;
    statusLabel.textContent = `Не удалось создать QR-код: ${error.message}`;
    statusLabel.classList.add('invite-qr-error');
  }
}

function setupExclusionsSection(group) {
  const exclusionForm = appRoot.querySelector('#exclusion-form');
  if (exclusionForm) {
    const giverSelect = exclusionForm.elements.giverId;
    const recipientSelect = exclusionForm.elements.recipientId;

    const preventSelfSelection = (changedSelect, counterpartSelect) => {
      for (const option of counterpartSelect.options) {
        option.disabled = option.value === changedSelect.value;
      }
      if (counterpartSelect.value === changedSelect.value) {
        counterpartSelect.value = [...counterpartSelect.options].find(option => !option.disabled)?.value || '';
      }
    };

    giverSelect.addEventListener('change', () => preventSelfSelection(giverSelect, recipientSelect));
    recipientSelect.addEventListener('change', () => preventSelfSelection(recipientSelect, giverSelect));
    preventSelfSelection(giverSelect, recipientSelect);

    exclusionForm.addEventListener('submit', async event => {
      event.preventDefault();
      const formData = new FormData(exclusionForm);
      const submitButton = exclusionForm.querySelector('button[type="submit"]');
      try {
        await runWithBusyButton(submitButton, async () => {
          await santaApi.addExclusion(group.id, {
            giverId: formData.get('giverId'),
            recipientId: formData.get('recipientId')
          });
          showToast('Исключение сохранено.');
          await openGroupWorkspace(group.id);
        });
      } catch (error) {
        showErrorToast(error);
      }
    });
  }

  appRoot.querySelectorAll('[data-remove-exclusion]').forEach(button => {
    button.addEventListener('click', async event => {
      try {
        await runWithBusyButton(event.currentTarget, async () => {
          await santaApi.removeExclusion(group.id, event.currentTarget.dataset.removeExclusion);
          showToast('Исключение удалено.');
          await openGroupWorkspace(group.id);
        });
      } catch (error) {
        showErrorToast(error);
      }
    });
  });
}

function setupGroupSettingsSection(group) {
  const settingsForm = appRoot.querySelector('#group-settings-form');
  if (!settingsForm) return;

  settingsForm.addEventListener('submit', async event => {
    event.preventDefault();
    if (!validateFormDatePickers(settingsForm)) return;

    const formData = new FormData(settingsForm);
    const drawDateKey = String(formData.get('drawDate'));
    const exchangeDateKey = String(formData.get('giftExchangeDate'));
    if (exchangeDateKey < drawDateKey) {
      showToast('Дата вручения не может быть раньше даты жеребьёвки.');
      return;
    }

    const submitButton = settingsForm.querySelector('button[type="submit"]');
    try {
      await runWithBusyButton(submitButton, async () => {
        await santaApi.updateGroup(group.id, {
          name: String(formData.get('name')).trim(),
          budget: Number(formData.get('budget')),
          drawDate: toUtcNoonIso(drawDateKey),
          giftExchangeDate: toUtcNoonIso(exchangeDateKey)
        });
        showToast('Настройки группы сохранены.');
        await openGroupWorkspace(group.id);
      });
    } catch (error) {
      showErrorToast(error);
    }
  });
}

function setupWishlistSection(group) {
  const itemsContainer = appRoot.querySelector('#wishlist-items');
  const wishlistForm = appRoot.querySelector('#wishlist-form');
  const wishlistPreview = appRoot.querySelector('#wishlist-preview');
  const editToggleButton = appRoot.querySelector('#wishlist-edit-toggle');
  let savedWishlist = { items: [], doNotGift: '' };

  const setControlsDisabled = isDisabled => {
    wishlistForm.querySelectorAll('input, textarea, button').forEach(element => {
      element.disabled = isDisabled;
    });
  };

  const appendWishlistRow = (item = {}) => {
    const row = document.createElement('div');
    row.className = 'wishlist-row';
    row.innerHTML = `
      <label>Пожелание<input name="itemName" maxlength="140" placeholder="Например, книга"></label>
      <label>Ссылка<input name="itemUrl" type="url" placeholder="https://"></label>
      <label>Размеры<input name="itemSizes" maxlength="100" placeholder="Размер, цвет"></label>
      <label>Комментарий<input name="itemComment" maxlength="300" placeholder="Издание или детали"></label>
      <button type="button" class="remove-item" aria-label="Удалить пожелание">×</button>`;
    row.querySelector('[name="itemName"]').value = item.name || '';
    row.querySelector('[name="itemUrl"]').value = item.url || '';
    row.querySelector('[name="itemSizes"]').value = item.sizes || '';
    row.querySelector('[name="itemComment"]').value = item.comment || '';
    row.querySelector('.remove-item').addEventListener('click', () => row.remove());
    itemsContainer.append(row);
  };

  const populateEditor = wishlist => {
    itemsContainer.replaceChildren();
    if (wishlist.items.length) wishlist.items.forEach(appendWishlistRow);
    else appendWishlistRow();
    wishlistForm.elements.doNotGift.value = wishlist.doNotGift || '';
  };

  const updateToggleLabel = () => {
    editToggleButton.textContent = savedWishlist.items.length || savedWishlist.doNotGift
      ? 'Изменить'
      : 'Добавить пожелания';
  };

  const closeWishlistEditor = () => {
    populateEditor(savedWishlist);
    wishlistForm.hidden = true;
    editToggleButton.disabled = false;
    updateToggleLabel();
  };

  setControlsDisabled(true);
  appRoot.querySelector('#add-wishlist-item').addEventListener('click', () => appendWishlistRow());
  editToggleButton.addEventListener('click', () => {
    wishlistForm.hidden = false;
    editToggleButton.disabled = true;
    wishlistForm.querySelector('[name="itemName"]')?.focus();
  });
  appRoot.querySelector('#wishlist-cancel').addEventListener('click', closeWishlistEditor);

  santaApi.getWishlist(group.id).then(loaded => {
    if (appState.activeGroup?.id !== group.id) return;
    savedWishlist = {
      items: loaded.items || [],
      doNotGift: loaded.doNotGift || ''
    };
    populateEditor(savedWishlist);
    wishlistPreview.innerHTML = renderWishlistSummary(savedWishlist);
    editToggleButton.disabled = false;
    updateToggleLabel();
    setControlsDisabled(false);
  }).catch(error => {
    if (wishlistPreview.isConnected) {
      wishlistPreview.textContent = `Не удалось загрузить вишлист: ${error.message}`;
    }
  });

  wishlistForm.addEventListener('submit', async event => {
    event.preventDefault();
    const items = [...itemsContainer.querySelectorAll('.wishlist-row')]
      .map(row => ({
        name: row.querySelector('[name="itemName"]').value.trim(),
        url: row.querySelector('[name="itemUrl"]').value.trim() || null,
        comment: row.querySelector('[name="itemComment"]').value.trim() || null,
        sizes: row.querySelector('[name="itemSizes"]').value.trim() || null
      }))
      .filter(item => item.name);

    const doNotGift = wishlistForm.elements.doNotGift.value.trim();
    const submitButton = wishlistForm.querySelector('button[type="submit"]');

    try {
      await runWithBusyButton(submitButton, async () => {
        await santaApi.saveWishlist(group.id, { doNotGift, items });
        savedWishlist = { items, doNotGift };
        wishlistPreview.innerHTML = renderWishlistSummary(savedWishlist);
        closeWishlistEditor();
        showToast('Вишлист сохранён.');
      });
    } catch (error) {
      showErrorToast(error);
    }
  });
}

async function setupChatSection(group) {
  const conversationsContainer = appRoot.querySelector('#chat-conversations');
  if (!conversationsContainer) return;

  appState.activeChatConversation = null;
  appState.chatConversations = [];

  conversationsContainer.addEventListener('click', async event => {
    const button = event.target.closest('[data-chat-assignment]');
    if (!button) return;

    const conversation = appState.chatConversations.find(
      item => item.assignmentId === button.dataset.chatAssignment
    );
    if (!conversation) return;

    try {
      await runWithBusyButton(button, () => openChatThread(group, conversation));
    } catch (error) {
      showErrorToast(error);
    }
  });

  appRoot.querySelector('#chat-refresh').addEventListener('click', async event => {
    if (!appState.activeChatConversation) return;
    try {
      await runWithBusyButton(event.currentTarget, () => openChatThread(group, appState.activeChatConversation));
    } catch (error) {
      showErrorToast(error);
    }
  });

  const chatForm = appRoot.querySelector('#chat-form');
  const messageInput = appRoot.querySelector('#chat-message-input');

  chatForm.addEventListener('submit', async event => {
    event.preventDefault();
    if (!appState.activeChatConversation) return;

    const submitButton = chatForm.querySelector('button[type="submit"]');
    try {
      await runWithBusyButton(submitButton, async () => {
        await santaApi.sendChatMessage(
          group.id,
          appState.activeChatConversation.assignmentId,
          messageInput.value
        );
        messageInput.value = '';
        await openChatThread(group, appState.activeChatConversation);
        await refreshChatConversationList(group);
      });
    } catch (error) {
      appRoot.querySelector('#chat-error').textContent = error.message;
    }
  });

  messageInput.addEventListener('keydown', event => {
    if (event.key !== 'Enter' || event.shiftKey || event.isComposing || !messageInput.value.trim()) return;
    event.preventDefault();
    chatForm.requestSubmit();
  });

  await refreshChatConversationList(group);
}

async function refreshChatConversationList(group) {
  const container = appRoot.querySelector('#chat-conversations');
  if (!container) return;

  try {
    appState.chatConversations = await santaApi.listChatConversations(group.id);
    if (appState.activeGroup?.id !== group.id || !container.isConnected) return;

    container.innerHTML = appState.chatConversations.length
      ? appState.chatConversations.map(conversation => `
          <button class="chat-conversation ${appState.activeChatConversation?.assignmentId === conversation.assignmentId ? 'is-selected' : ''}" type="button" data-chat-assignment="${escapeHtml(conversation.assignmentId)}">
            <span class="chat-conversation-copy">
              <strong>${escapeHtml(conversation.title)}</strong>
              <span>${escapeHtml(conversation.lastMessage || 'Переписка пока пустая')}</span>
            </span>
            <span aria-hidden="true">›</span>
          </button>`).join('')
      : '<p class="chat-empty muted small-copy">Нет активных переписок в этой группе.</p>';
  } catch (error) {
    if (container.isConnected) {
      container.innerHTML = `<p class="notification-error">${escapeHtml(error.message)}</p>`;
    }
  }
}

async function openChatThread(group, conversation) {
  const messages = await santaApi.listChatMessages(group.id, conversation.assignmentId);
  if (appState.activeGroup?.id !== group.id) return;

  appState.activeChatConversation = conversation;
  const threadSection = appRoot.querySelector('#chat-thread');
  const messagesContainer = appRoot.querySelector('#chat-messages');

  appRoot.querySelector('#chat-title').textContent = conversation.title;
  appRoot.querySelector('#chat-error').textContent = '';

  messagesContainer.innerHTML = messages.length
    ? messages.map(message => `
        <article class="chat-message ${message.isMine ? 'chat-message-mine' : 'chat-message-other'}">
          <p class="chat-message-author">${message.isMine ? 'Вы' : conversation.isGiver ? 'Получатель' : 'Тайный Санта'}</p>
          <p>${escapeHtml(message.text)}</p>
          <time datetime="${escapeHtml(message.createdAtUtc)}">${escapeHtml(formatRuDate(message.createdAtUtc))}</time>
        </article>`).join('')
    : '<p class="chat-empty muted small-copy">Начните переписку с короткого приветствия.</p>';

  threadSection.hidden = false;
  messagesContainer.scrollTop = messagesContainer.scrollHeight;
  appRoot.querySelector('#chat-message-input')?.focus();
}

function setupGiftStatusActions(group) {
  const purchasedButton = appRoot.querySelector('#gift-purchased-btn');
  const receivedButton = appRoot.querySelector('#gift-received-btn');

  purchasedButton?.addEventListener('click', async () => {
    try {
      await runWithBusyButton(purchasedButton, async () => {
        await santaApi.markGiftPurchased(group.id);
        group.giftPurchased = true;
        purchasedButton.textContent = '✓ Подарок куплен';
        purchasedButton.className = 'button button-status-done button-small';
        showToast('Статус «подарок куплен» сохранён.');
        if (group.isOrganizer) await loadGiftProgress(group.id);
      });
      purchasedButton.disabled = true;
    } catch (error) {
      showErrorToast(error);
    }
  });

  receivedButton?.addEventListener('click', async () => {
    try {
      await runWithBusyButton(receivedButton, async () => {
        await santaApi.markGiftReceived(group.id);
        group.giftReceived = true;
        receivedButton.textContent = '✓ Подарок получен';
        receivedButton.className = 'button button-status-done button-small';
        showToast('Здорово, подарок получен!');
        if (group.isOrganizer) await loadGiftProgress(group.id);
      });
      receivedButton.disabled = true;
    } catch (error) {
      showErrorToast(error);
    }
  });
}

async function loadRecipientCard(group, summary) {
  if (summary.status === 'waiting') return;
  const panel = appRoot.querySelector('#recipient-panel');
  if (!panel) return;

  try {
    const recipient = await santaApi.getRecipient(group.id);
    if (appState.activeGroup?.id !== group.id || !panel.isConnected) return;

    const safeAvatar = parseSafeHttpUrl(recipient.avatarUrl || '');
    const avatarMarkup = safeAvatar
      ? `<img src="${escapeHtml(safeAvatar)}" alt="" width="52" height="52" class="recipient-avatar" data-avatar-fallback="">`
      : '';
    const avoidMarkup = recipient.doNotGift
      ? `<div class="wishlist-avoid"><span>Пожалуйста, не дарите</span><p>${escapeHtml(recipient.doNotGift)}</p></div>`
      : '';
    const wishlistMarkup = recipient.wishlist.length
      ? recipient.wishlist.map(renderWishlistCard).join('')
      : '<span class="muted small-copy">Участник пока не добавил пожеланий.</span>';

    panel.innerHTML = `
      <div class="recipient-heading">
        <div>
          <span class="recipient-gift" aria-hidden="true">🎁</span>
          <p class="eyebrow">Ваш получатель</p>
          <h2>${escapeHtml(recipient.displayName)}</h2>
        </div>
        ${avatarMarkup}
      </div>
      ${avoidMarkup}
      <div class="divider"></div>
      <p class="eyebrow">Его пожелания</p>
      <div class="wishlist-list recipient-wishlist">${wishlistMarkup}</div>`;
    bindAvatarFallbacks(panel);
  } catch (error) {
    if (panel.isConnected) {
      panel.innerHTML = `<span class="recipient-gift" aria-hidden="true">🎁</span><p class="eyebrow">Кому вы дарите</p><p class="muted small-copy">${escapeHtml(error.message)}</p>`;
    }
  }
}

async function loadGiftProgress(groupId) {
  const panel = appRoot.querySelector('#progress-panel');
  if (!panel) return;

  try {
    const progress = await santaApi.getGiftProgress(groupId);
    if (appState.activeGroup?.id !== groupId || !panel.isConnected) return;

    const purchasedPercent = progress.total ? Math.round((progress.purchased / progress.total) * 100) : 0;
    const receivedPercent = progress.total ? Math.round((progress.received / progress.total) * 100) : 0;

    panel.innerHTML = `
      <div class="progress-label"><span>Подарки куплены</span><span>${progress.purchased} / ${progress.total}</span></div>
      <div class="progress-track"><div class="progress-fill" style="width:${purchasedPercent}%"></div></div>
      <div class="progress-label progress-label-spaced"><span>Подарки получены</span><span>${progress.received} / ${progress.total}</span></div>
      <div class="progress-track"><div class="progress-fill" style="width:${receivedPercent}%"></div></div>`;
  } catch (error) {
    if (panel.isConnected) panel.textContent = error.message;
  }
}

async function loadRevealedPairs(groupId) {
  const panel = appRoot.querySelector('#reveal-panel');
  if (!panel) return;

  try {
    const pairs = await santaApi.getRevealedPairs(groupId);
    if (appState.activeGroup?.id !== groupId || !panel.isConnected) return;

    panel.innerHTML = pairs.length
      ? `<div class="wishlist-list">${pairs.map(pair => `<div class="reveal-row"><span>${escapeHtml(pair.giver)}</span><span>→</span><strong>${escapeHtml(pair.recipient)}</strong></div>`).join('')}</div>`
      : 'Пары появятся после жеребьёвки.';
  } catch (error) {
    if (panel.isConnected) panel.textContent = error.message;
  }
}

function setupGlobalControls() {
  setupDatePickerDelegation(appRoot);

  // Закрываем раскрытое «Меню группы» при клике вне его или нажатии Escape.
  document.addEventListener('click', event => {
    const openMenu = appRoot.querySelector('.group-menu[open]');
    if (openMenu && !openMenu.contains(event.target)) {
      openMenu.removeAttribute('open');
    }
  });

  document.addEventListener('keydown', event => {
    if (event.key === 'Escape') {
      appRoot.querySelector('.group-menu[open]')?.removeAttribute('open');
    }
  });

  document.querySelector('#settings-open').addEventListener('click', () => {
    const form = document.querySelector('#settings-form');
    const current = loadSession();
    form.elements.baseUrl.value = current.baseUrl;
    form.elements.token.value = current.token;
    settingsDialog.showModal();
  });

  document.querySelectorAll('#settings-dialog [data-close]').forEach(button => {
    button.addEventListener('click', () => settingsDialog.close());
  });

  document.querySelector('#settings-form').addEventListener('submit', event => {
    event.preventDefault();
    const formData = new FormData(event.currentTarget);
    saveSession(String(formData.get('baseUrl')).trim(), String(formData.get('token')).trim());
    settingsDialog.close();
    showToast('Настройки сохранены.');
    loadWorkspace();
  });

  document.querySelector('#notifications-open').addEventListener('click', () => {
    openNotificationsDialog({
      onUnreadChanged: refreshNotificationBadge,
      onOpenGroupByName: async groupName => {
        const matchedGroup = appState.groups.find(group => group.name === groupName);
        if (matchedGroup) await openGroupWorkspace(matchedGroup.id);
        else await loadWorkspace();
      }
    });
  });

  document.querySelector('#profile-open').addEventListener('click', async event => {
    try {
      await runWithBusyButton(event.currentTarget, async () => {
        const profile = await santaApi.getProfile();
        appState.currentUser = profile;
        openProfileDialog(profile, {
          onProfileUpdated: async updated => {
            appState.currentUser = updated;
            if (appState.activeGroup?.id) await openGroupWorkspace(appState.activeGroup.id);
            else await loadWorkspace();
          },
          onAccountDeleted: () => {
            window.history.replaceState(null, '', '/');
            renderAuthScreen();
          }
        });
      });
    } catch (error) {
      showErrorToast(error);
    }
  });

  document.querySelector('#logout').addEventListener('click', () => {
    clearAccessToken();
    window.history.replaceState(null, '', '/');
    renderAuthScreen('Вы вышли из аккаунта.');
  });
}

setupGlobalControls();
loadWorkspace();

window.addEventListener('storage', event => {
  if (event.key !== ACCESS_TOKEN_STORAGE_KEY) return;

  if (event.newValue) {
    loadWorkspace();
    return;
  }

  appState.currentUser = null;
  appState.groups = [];
  appState.activeGroup = null;
  window.history.replaceState(null, '', '/');
  renderAuthScreen('Вы вышли из аккаунта.');
});
