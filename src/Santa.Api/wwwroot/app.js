import { api, connectionSettings, saveConnection } from './api.js';

const app = document.querySelector('#app');
const settingsDialog = document.querySelector('#settings-dialog');
const toastElement = document.querySelector('#toast');
const INVITE_BASE_URL_KEY = 'santa.inviteBaseUrl';
let groupSummaries = [];
let activeGroup = null;
let activeChatConversation = null;
let chatConversations = [];
let toastTimer;
let inviteQrObjectUrl = null;
let inviteQrRequestId = 0;
let inviteBaseUrl = location.origin;

const escapeHtml = (value = '') => String(value).replace(/[&<>"']/g, character => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[character]);
const formatDate = value => new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long', year: 'numeric' }).format(new Date(value));
const todayInput = () => new Date(Date.now() - new Date().getTimezoneOffset() * 60000).toISOString().slice(0, 10);
const dateInput = value => new Date(value).toISOString().slice(0, 10);
const initials = value => (value || 'С').trim().slice(0, 1).toLocaleUpperCase('ru-RU');
const parseDateInput = value => {
  const [year, month, day] = value.split('-').map(Number);
  return new Date(Date.UTC(year, month - 1, day));
};
const formatDateInput = value => new Intl.DateTimeFormat('ru-RU', {
  day: 'numeric',
  month: 'long',
  year: 'numeric',
  timeZone: 'UTC'
}).format(parseDateInput(value));
const dateKey = date => [
  date.getUTCFullYear(),
  String(date.getUTCMonth() + 1).padStart(2, '0'),
  String(date.getUTCDate()).padStart(2, '0')
].join('-');
const isLoopbackHost = host => ['localhost', '127.0.0.1', '[::1]'].includes(host);
const safeHttpUrl = value => {
  try {
    const url = new URL(value);
    return ['http:', 'https:'].includes(url.protocol) ? url.href : '';
  } catch {
    return '';
  }
};
const savedInviteBaseUrl = safeHttpUrl(localStorage.getItem(INVITE_BASE_URL_KEY) || '');
if (savedInviteBaseUrl) {
  const savedHost = new URL(savedInviteBaseUrl).hostname;
  if (isLoopbackHost(savedHost) && !isLoopbackHost(location.hostname)) {
    localStorage.removeItem(INVITE_BASE_URL_KEY);
  } else {
    inviteBaseUrl = new URL(savedInviteBaseUrl).origin;
  }
}
let openDatePicker = null;

function renderDatePicker(name, value = '', minDate = '') {
  const initialDate = value || minDate || todayInput();
  return `<div class="date-picker" data-date-picker data-calendar-month="${initialDate.slice(0, 7)}" data-min-date="${escapeHtml(minDate)}">
    <input type="hidden" name="${escapeHtml(name)}" value="${escapeHtml(value)}" data-date-value>
    <button class="date-picker-trigger" type="button" data-date-trigger aria-haspopup="dialog" aria-expanded="false" aria-invalid="false">
      <span data-date-label>${value ? escapeHtml(formatDateInput(value)) : 'Выберите дату'}</span><svg class="date-picker-icon" viewBox="0 0 20 20" fill="none" aria-hidden="true">
        <rect x="3" y="4.5" width="14" height="12.5" rx="2" stroke="currentColor" stroke-width="1.5"/>
        <path d="M6.5 2.75v3.5M13.5 2.75v3.5M3.5 8h13" stroke="currentColor" stroke-width="1.5" stroke-linecap="round"/>
        <path d="M6.5 11.5h.01M10 11.5h.01M13.5 11.5h.01M6.5 14.5h.01M10 14.5h.01" stroke="currentColor" stroke-width="2" stroke-linecap="round"/>
      </svg>
    </button>
    <div class="calendar-popover" data-date-popover role="dialog" aria-label="Выбор даты" hidden>
      <div class="calendar-heading">
        <button class="calendar-nav-button" type="button" data-calendar-prev aria-label="Предыдущий месяц">‹</button>
        <strong data-calendar-month-label></strong>
        <button class="calendar-nav-button" type="button" data-calendar-next aria-label="Следующий месяц">›</button>
      </div>
      <div class="calendar-weekdays" aria-hidden="true"><span>Пн</span><span>Вт</span><span>Ср</span><span>Чт</span><span>Пт</span><span>Сб</span><span>Вс</span></div>
      <div class="calendar-days" data-calendar-days></div>
      <p class="date-picker-error" data-date-error hidden>Выберите дату.</p>
    </div>
  </div>`;
}

function updateDatePicker(picker) {
  const [year, month] = picker.dataset.calendarMonth.split('-').map(Number);
  const firstDay = new Date(Date.UTC(year, month - 1, 1));
  const mondayOffset = (firstDay.getUTCDay() + 6) % 7;
  const startTime = firstDay.getTime() - mondayOffset * 86_400_000;
  const selectedDate = picker.querySelector('[data-date-value]').value;
  const minimumDate = picker.dataset.minDate;
  const monthLabel = new Intl.DateTimeFormat('ru-RU', {
    month: 'long',
    year: 'numeric',
    timeZone: 'UTC'
  }).format(firstDay);

  picker.querySelector('[data-calendar-month-label]').textContent = monthLabel;
  picker.querySelector('[data-calendar-days]').innerHTML = Array.from({ length: 42 }, (_, dayIndex) => {
    const calendarDate = new Date(startTime + dayIndex * 86_400_000);
    const calendarDateKey = dateKey(calendarDate);
    const isOutsideMonth = calendarDate.getUTCMonth() !== month - 1;
    const isSelected = calendarDateKey === selectedDate;
    const isDisabled = Boolean(minimumDate && calendarDateKey < minimumDate);
    const classes = [
      'calendar-day',
      isOutsideMonth ? 'calendar-day-outside' : '',
      isSelected ? 'is-selected' : ''
    ].filter(Boolean).join(' ');
    const accessibleDate = formatDateInput(calendarDateKey);

    return `<button class="${classes}" type="button" data-calendar-day="${calendarDateKey}" aria-label="${accessibleDate}" aria-pressed="${isSelected}" tabindex="${isSelected ? '0' : '-1'}" ${isDisabled ? 'disabled' : ''}>${calendarDate.getUTCDate()}</button>`;
  }).join('');

  const activeDay = picker.querySelector('.calendar-day.is-selected:not(:disabled)')
    || picker.querySelector('.calendar-day:not(:disabled)');
  if (activeDay) activeDay.tabIndex = 0;

  const monthKey = `${year}-${String(month).padStart(2, '0')}`;
  picker.querySelector('[data-calendar-prev]').disabled = Boolean(minimumDate && monthKey <= minimumDate.slice(0, 7));
}

function closeDatePicker(restoreFocus = false) {
  if (!openDatePicker) return;

  const picker = openDatePicker;
  picker.querySelector('[data-date-popover]').hidden = true;
  picker.querySelector('[data-date-trigger]').setAttribute('aria-expanded', 'false');
  openDatePicker = null;
  if (restoreFocus) picker.querySelector('[data-date-trigger]').focus();
}

function validateDatePickerForm(form) {
  const emptyPicker = [...form.querySelectorAll('[data-date-picker]')].find(picker => !picker.querySelector('[data-date-value]').value);
  if (!emptyPicker) return true;

  closeDatePicker();
  openDatePicker = emptyPicker;
  updateDatePicker(emptyPicker);
  emptyPicker.querySelector('[data-date-popover]').hidden = false;
  emptyPicker.querySelector('[data-date-trigger]').setAttribute('aria-expanded', 'true');
  emptyPicker.querySelector('[data-date-trigger]').setAttribute('aria-invalid', 'true');
  emptyPicker.querySelector('[data-date-error]').hidden = false;
  emptyPicker.dataset.invalid = 'true';
  emptyPicker.querySelector('[data-date-trigger]').focus();
  return false;
}

app.addEventListener('click', event => {
  const target = event.target instanceof Element ? event.target : null;
  const datePicker = target?.closest('[data-date-picker]');
  const trigger = target?.closest('[data-date-trigger]');

  if (trigger && datePicker) {
    if (openDatePicker === datePicker) {
      closeDatePicker();
      return;
    }

    closeDatePicker();
    openDatePicker = datePicker;
    if (!datePicker.dataset.calendarMonth) {
      datePicker.dataset.calendarMonth = datePicker.querySelector('[data-date-value]').value.slice(0, 7) || todayInput().slice(0, 7);
    }
    updateDatePicker(datePicker);
    datePicker.querySelector('[data-date-popover]').hidden = false;
    trigger.setAttribute('aria-expanded', 'true');
    const selectedDay = datePicker.querySelector('.calendar-day.is-selected:not(:disabled)');
    (selectedDay || datePicker.querySelector('.calendar-day:not(:disabled)'))?.focus();
    return;
  }

  if (target?.closest('[data-calendar-prev]') && datePicker) {
    const [year, month] = datePicker.dataset.calendarMonth.split('-').map(Number);
    datePicker.dataset.calendarMonth = dateKey(new Date(Date.UTC(year, month - 2, 1))).slice(0, 7);
    updateDatePicker(datePicker);
    return;
  }

  if (target?.closest('[data-calendar-next]') && datePicker) {
    const [year, month] = datePicker.dataset.calendarMonth.split('-').map(Number);
    datePicker.dataset.calendarMonth = dateKey(new Date(Date.UTC(year, month, 1))).slice(0, 7);
    updateDatePicker(datePicker);
    return;
  }

  const selectedDay = target?.closest('[data-calendar-day]');
  if (selectedDay && datePicker) {
    datePicker.querySelector('[data-date-value]').value = selectedDay.dataset.calendarDay;
    datePicker.querySelector('[data-date-label]').textContent = formatDateInput(selectedDay.dataset.calendarDay);
    datePicker.querySelector('[data-date-trigger]').setAttribute('aria-label', `Выбранная дата: ${formatDateInput(selectedDay.dataset.calendarDay)}`);
    datePicker.querySelector('[data-date-trigger]').setAttribute('aria-invalid', 'false');
    datePicker.querySelector('[data-date-error]').hidden = true;
    delete datePicker.dataset.invalid;
    closeDatePicker(true);
    return;
  }

  if (openDatePicker && !datePicker) closeDatePicker();
});

document.addEventListener('click', event => {
  if (openDatePicker && !openDatePicker.contains(event.target)) closeDatePicker();
});

document.addEventListener('keydown', event => {
  if (event.key === 'Escape' && openDatePicker) closeDatePicker(true);

  const focusedDay = event.target.closest?.('[data-calendar-day]');
  const dayOffsets = { ArrowLeft: -1, ArrowRight: 1, ArrowUp: -7, ArrowDown: 7 };
  if (!focusedDay || !openDatePicker || !dayOffsets[event.key]) return;

  const nextDate = new Date(parseDateInput(focusedDay.dataset.calendarDay).getTime() + dayOffsets[event.key] * 86_400_000);
  const nextDateKey = dateKey(nextDate);
  if (openDatePicker.dataset.minDate && nextDateKey < openDatePicker.dataset.minDate) return;

  event.preventDefault();
  openDatePicker.dataset.calendarMonth = nextDateKey.slice(0, 7);
  updateDatePicker(openDatePicker);
  const nextDay = openDatePicker.querySelector(`[data-calendar-day="${nextDateKey}"]`);
  if (nextDay && !nextDay.disabled) {
    openDatePicker.querySelectorAll('.calendar-day').forEach(day => { day.tabIndex = -1; });
    nextDay.tabIndex = 0;
    nextDay.focus();
  }
});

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
  inviteQrRequestId += 1;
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
  document.querySelector('#notifications-open').hidden = !isSignedIn;
  document.querySelector('#profile-open').hidden = !isSignedIn;
  document.querySelector('#logout').hidden = !isSignedIn;
}

async function refreshNotificationCount() {
  if (!connectionSettings().token) return;
  const count = await api.unreadNotificationCount();
  const countElement = document.querySelector('#notification-count');
  countElement.textContent = count > 99 ? '99+' : String(count);
  countElement.hidden = count === 0;
  document.querySelector('#notifications-open').setAttribute(
    'aria-label',
    count ? `Уведомления, непрочитанных: ${count}` : 'Уведомления'
  );
}

function renderNotificationList(dialog, notifications) {
  const list = dialog.querySelector('#notification-list');
  if (!notifications.length) {
    list.innerHTML = '<div class="notification-empty"><span aria-hidden="true">✦</span><h3>Пока всё спокойно</h3><p>Здесь появятся новости о ваших группах.</p></div>';
    return;
  }

  list.innerHTML = notifications.map(notification => `
    <article
      class="notification-card ${notification.isRead ? '' : 'notification-unread'}"
      style="cursor: pointer;"
      role="button"
      tabindex="0"
      data-open-notification-group="${escapeHtml(notification.groupId || '')}"
      data-open-notification-group-name="${escapeHtml(notification.groupName || '')}"
      data-notification-read-id="${notification.isRead ? '' : escapeHtml(notification.id)}"
    >
      <div class="notification-card-heading">
        <div><p class="eyebrow">${escapeHtml(notification.groupName)}</p><h3>${escapeHtml(notification.title)}</h3></div>
        ${notification.isRead ? '' : '<span class="notification-dot" aria-label="Новое"></span>'}
      </div>
      <p>${escapeHtml(notification.message)}</p>
      <div class="notification-card-footer">
        <time datetime="${escapeHtml(notification.createdAtUtc)}">${escapeHtml(formatDate(notification.createdAtUtc))}</time>
        ${notification.isRead ? '' : `<button class="button button-quiet button-small" type="button" data-mark-notification="${escapeHtml(notification.id)}">Понятно</button>`}
      </div>
    </article>`).join('');
}

async function openNotifications() {
  const dialog = document.createElement('dialog');
  dialog.className = 'dialog notification-dialog';
  dialog.innerHTML = `<section class="dialog-card">
    <div class="dialog-heading">
      <div><p class="eyebrow">Ваши группы</p><h2>Уведомления</h2></div>
      <div class="button-row">
        <button class="button button-quiet button-small" id="notifications-refresh" type="button">Обновить</button>
        <button class="icon-button" type="button" data-close aria-label="Закрыть">×</button>
      </div>
    </div>
    <div class="email-test-row"><p class="muted small-copy">Письмо отправится на email вашего аккаунта.</p><button class="button button-quiet button-small" id="email-test" type="button">Отправить тестовое письмо</button></div>
    <p id="email-test-status" class="small-copy" role="status" aria-live="polite"></p>
    <div id="notification-list" class="notification-list"><p class="muted small-copy">Загружаем уведомления…</p></div>
  </section>`;
  document.body.append(dialog);
  dialog.showModal();
  dialog.querySelector('[data-close]').addEventListener('click', () => dialog.close());
  dialog.addEventListener('close', () => dialog.remove());

  const reloadNotifications = async () => {
    renderNotificationList(dialog, await api.notifications());
    await refreshNotificationCount();
  };

  dialog.querySelector('#notifications-refresh').addEventListener('click', async event => {
    try {
      await runButtonAction(event.currentTarget, reloadNotifications);
    } catch (error) {
      showError(error);
    }
  });

  dialog.querySelector('#email-test').addEventListener('click', async event => {
    const status = dialog.querySelector('#email-test-status');
    status.textContent = '';
    try {
      await runButtonAction(event.currentTarget, async () => {
        const result = await api.sendTestEmail();
        status.textContent = `${result.message} Проверьте входящие и папку «Спам».`;
      });
    } catch (error) {
      status.textContent = error.message;
    }
  });

  dialog.querySelector('#notification-list').addEventListener('click', async event => {
    const markButton = event.target.closest('[data-mark-notification]');
    if (markButton) {
      try {
        await runButtonAction(markButton, async () => {
          await api.markNotificationRead(markButton.dataset.markNotification);
          await reloadNotifications();
        });
      } catch (error) {
        showError(error);
      }
      return;
    }

    const card = event.target.closest('[data-open-notification-group]');
    if (!card) return;

    try {
      if (card.dataset.notificationReadId) {
        await api.markNotificationRead(card.dataset.notificationReadId);
        await refreshNotificationCount();
      }
      const targetGroupId = card.dataset.openNotificationGroup
        || groupSummaries.find(group => group.name === card.dataset.openNotificationGroupName)?.id;
      dialog.close();
      if (targetGroupId) await openGroup(targetGroupId);
      else await loadHome();
    } catch (error) {
      showError(error);
    }
  });

  try {
    await reloadNotifications();
  } catch (error) {
    dialog.querySelector('#notification-list').innerHTML = `<p class="notification-error">${escapeHtml(error.message)}</p>`;
  }
}

function openProfile(profile) {
  const dialog = document.createElement('dialog');
  dialog.className = 'dialog profile-dialog';
  const avatarUrl = safeHttpUrl(profile.avatarUrl || '');
  dialog.innerHTML = `<section class="dialog-card">
    <div class="dialog-heading">
      <div class="profile-heading">
        <span class="profile-avatar" id="profile-avatar-preview" aria-hidden="true">${avatarUrl ? `<img src="${escapeHtml(avatarUrl)}" alt="">` : escapeHtml(initials(profile.displayName))}</span>
        <div><p class="eyebrow">Ваш аккаунт</p><h2>Профиль</h2></div>
      </div>
      <button class="icon-button" type="button" data-close aria-label="Закрыть">×</button>
    </div>
    <form id="profile-form" class="stack">
      <label>Имя<input name="displayName" required minlength="2" maxlength="80" value="${escapeHtml(profile.displayName)}"></label>
      <label>Ссылка на аватар<input name="avatarUrl" type="url" maxlength="2048" placeholder="https://example.com/avatar.jpg" value="${escapeHtml(profile.avatarUrl || '')}"></label>
      <p class="notification-error" id="profile-error" role="alert"></p>
      <button class="button button-primary" type="submit">Сохранить профиль</button>
    </form>
    <dl class="profile-details"><div><dt>Email</dt><dd>${escapeHtml(profile.email)}</dd></div></dl>
    <div class="profile-actions">
      <button class="button button-small" id="telegram-link-open" type="button">${profile.telegramLinked ? 'Обновить привязку Telegram' : 'Привязать Telegram'}</button>
      ${profile.telegramLinked ? '<button class="button button-quiet button-small" id="telegram-unlink" type="button">Отвязать Telegram</button>' : ''}
      <p class="muted small-copy" id="telegram-link-status"></p>
    </div>
    <p class="muted small-copy">Профиль виден только вам. Участники группы видят ваше имя.</p>
    <div class="profile-actions">
      <button class="button button-danger button-small" id="account-delete-open" type="button">Удалить аккаунт</button>
    </div>
  </section>`;
  document.body.append(dialog);
  dialog.showModal();
  dialog.querySelector('[data-close]').addEventListener('click', () => dialog.close());
  dialog.addEventListener('close', () => dialog.remove());
  const profileForm = dialog.querySelector('#profile-form');
  const updateAvatarPreview = () => {
    const preview = dialog.querySelector('#profile-avatar-preview');
    const imageUrl = safeHttpUrl(profileForm.elements.avatarUrl.value.trim());
    preview.innerHTML = imageUrl
      ? `<img src="${escapeHtml(imageUrl)}" alt="">`
      : escapeHtml(initials(profileForm.elements.displayName.value));
  };
  profileForm.elements.avatarUrl.addEventListener('input', updateAvatarPreview);
  profileForm.elements.displayName.addEventListener('input', updateAvatarPreview);
  profileForm.addEventListener('submit', async event => {
    event.preventDefault();
    const submitButton = profileForm.querySelector('button[type="submit"]');
    try {
      await runButtonAction(submitButton, async () => {
        await api.updateProfile({
          displayName: profileForm.elements.displayName.value.trim(),
          avatarUrl: profileForm.elements.avatarUrl.value.trim() || null
        });
        const groupId = activeGroup?.id;
        dialog.close();
        if (groupId) await openGroup(groupId);
        else await loadHome();
        toast('Профиль обновлён.');
      });
    } catch (error) {
      dialog.querySelector('#profile-error').textContent = error.message;
    }
  });
  dialog.querySelector('#telegram-link-open').addEventListener('click', async event => {
    const status = dialog.querySelector('#telegram-link-status');
    try {
      await runButtonAction(event.currentTarget, async () => {
        const link = await api.telegramLinkCode();
        const deepLink = link.deepLink
          ? `<a class="button button-primary" href="${escapeHtml(link.deepLink)}" target="_blank" rel="noopener">Открыть Telegram и привязать</a>`
          : `<strong>/start ${escapeHtml(link.code)}</strong>`;
        status.innerHTML = `${deepLink}<br><span class="small-copy">Код действителен до ${escapeHtml(formatDate(link.expiresAtUtc))}. Если Telegram уже открыт, отправьте команду вручную: <strong>/start ${escapeHtml(link.code)}</strong></span>`;
      });
    } catch (error) {
      status.textContent = error.message;
    }
  });
  dialog.querySelector('#telegram-unlink')?.addEventListener('click', async event => {
    const status = dialog.querySelector('#telegram-link-status');
    try {
      await runButtonAction(event.currentTarget, async () => {
        await api.telegramUnlink();
        dialog.close();
        await loadHome();
        toast('Telegram отвязан.');
      });
    } catch (error) {
      status.textContent = error.message;
    }
  });
  dialog.querySelector('#account-delete-open').addEventListener('click', async event => {
    try {
      await runButtonAction(event.currentTarget, async () => {
        dialog.close();
        await openAccountDeletionDialog();
      });
    } catch (error) {
      showError(error);
    }
  });
}

async function openAccountDeletionDialog() {
  const impact = await api.accountDeletionImpact();
  const preservedGroups = impact.groups.filter(group => group.willBePreserved);
  const removedGroups = impact.groups.filter(group => group.isOrganizer && !group.willBePreserved);
  const missingSuccessors = preservedGroups.filter(group => group.eligibleSuccessors.length === 0);
  const transferFields = preservedGroups.map(group => `
    <label>${escapeHtml(group.name)} · обмен ${escapeHtml(formatDate(group.giftExchangeDate))}
      <select name="successor" data-transfer-group="${escapeHtml(group.id)}" required>
        <option value="">Выберите нового организатора</option>
        ${group.eligibleSuccessors.map(candidate => `<option value="${escapeHtml(candidate.userId)}">${escapeHtml(candidate.displayName)}</option>`).join('')}
      </select>
    </label>`).join('');
  const dialog = document.createElement('dialog');
  dialog.className = 'dialog account-delete-dialog';
  dialog.innerHTML = `<form class="dialog-card" id="account-delete-form">
    <div class="dialog-heading"><div><p class="eyebrow">Подтвердите действие</p><h2>Удалить аккаунт?</h2></div><button class="icon-button" type="button" data-close aria-label="Закрыть">×</button></div>
    <p class="muted small-copy">Это действие нельзя отменить. ${impact.groups.length ? 'Участники ваших групп получат уведомление.' : 'Вы не состоите в группах.'}</p>
    ${preservedGroups.length ? `<div class="account-delete-section"><h3>Эти группы сохранятся</h3><p class="muted small-copy">До обмена меньше недели. Выберите нового организатора для каждой группы. Если жеребьёвка уже состоялась, запись о вас останется обезличенной, чтобы не менять пары.</p>${transferFields}</div>` : ''}
    ${removedGroups.length ? `<div class="account-delete-section"><h3>Эти группы будут удалены</h3><ul>${removedGroups.map(group => `<li>${escapeHtml(group.name)} · обмен ${escapeHtml(formatDate(group.giftExchangeDate))}</li>`).join('')}</ul></div>` : ''}
    ${missingSuccessors.length ? '<p class="notification-error">В одной из сохраняемых групп пока нет другого участника. Добавьте участника и повторите удаление.</p>' : ''}
    <p class="notification-error" id="account-delete-error" role="alert"></p>
    <div class="button-row"><button class="button button-quiet" type="button" data-close>Отмена</button><button class="button button-danger" type="submit" ${missingSuccessors.length ? 'disabled' : ''}>Удалить аккаунт</button></div>
  </form>`;
  document.body.append(dialog);
  dialog.showModal();
  dialog.querySelectorAll('[data-close]').forEach(button => button.addEventListener('click', () => dialog.close()));
  dialog.addEventListener('close', () => dialog.remove());
  dialog.querySelector('form').addEventListener('submit', async event => {
    event.preventDefault();
    const organizerTransfers = [...dialog.querySelectorAll('[data-transfer-group]')].map(select => ({
      groupId: select.dataset.transferGroup,
      newOrganizerUserId: select.value
    }));

    try {
      const submitButton = event.currentTarget.querySelector('button[type="submit"]');
      await runButtonAction(submitButton, async () => {
        await api.deleteAccount({ organizerTransfers });
        saveConnection(connectionSettings().baseUrl, '');
        dialog.close();
        renderAuth();
        toast('Аккаунт удалён. Участники групп получат уведомления.');
      });
    } catch (error) {
      dialog.querySelector('#account-delete-error').textContent = error.message;
    }
  });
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
  const emailInput = form.elements.email;
  const passwordInput = form.elements.password;
  const title = app.querySelector('#auth-title');
  const submit = app.querySelector('#auth-submit');
  const switchButton = app.querySelector('#auth-switch');
  let isRegistering = false;

  const validateEmail = () => {
    emailInput.setCustomValidity(emailInput.validity.typeMismatch
      ? 'Введите email в формате name@example.com.'
      : '');
  };
  emailInput.addEventListener('input', validateEmail);
  emailInput.addEventListener('blur', () => {
    emailInput.value = emailInput.value.trim();
    validateEmail();
  });
  emailInput.addEventListener('invalid', () => {
    if (emailInput.validity.typeMismatch) {
      app.querySelector('#auth-error').textContent = 'Проверьте email: нужен формат name@example.com.';
    }
  });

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
    emailInput.value = emailInput.value.trim();
    validateEmail();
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
  const comment = wishlistItem.comment ? `<p>${escapeHtml(wishlistItem.comment)}</p>` : '';
  const sizes = wishlistItem.sizes ? `<p><span>Размер или цвет:</span> ${escapeHtml(wishlistItem.sizes)}</p>` : '';
  const link = url ? `<a href="${escapeHtml(url)}" target="_blank" rel="noopener noreferrer">Открыть ссылку ↗</a>` : '';

  return `<article class="wishlist-item-card">
    <h3>${escapeHtml(wishlistItem.name)}</h3>
    ${comment}${sizes}${link}
  </article>`;
}

function renderWishlistPreview(wishlist) {
  const items = wishlist.items || [];
  const itemList = items.length
    ? `<div class="wishlist-list">${items.map(renderWishlistItem).join('')}</div>`
    : '<p class="wishlist-empty">Пока нет пожеланий. Нажмите «Добавить пожелания», чтобы заполнить вишлист.</p>';
  const doNotGift = wishlist.doNotGift
    ? `<div class="wishlist-avoid"><span>Пожалуйста, не дарите</span><p>${escapeHtml(wishlist.doNotGift)}</p></div>`
    : '';

  return `${itemList}${doNotGift}`;
}

async function loadHome() {
  releaseInviteQr();
  if (!connectionSettings().token) {
    renderAuth();
    return;
  }
  setSignedIn(true);
  loading('Загружаем ваши группы…');
  refreshNotificationCount().catch(error => {
    console.error('Не удалось обновить счётчик уведомлений.', error);
    if (error.status !== 401) showError(new Error(`Уведомления не загрузились: ${error.message}`));
  });
try {
    groupSummaries = await api.groups();
    const params = new URLSearchParams(location.search);
    const inviteCode = params.get('invite');
    const savedGroupId = params.get('group');
    if (savedGroupId && !inviteCode && groupSummaries.some(group => group.id === savedGroupId)) {
      await openGroup(savedGroupId);
      return;
    }
    renderHome();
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
      <label>Дата жеребьёвки${renderDatePicker('drawDate', '', todayInput())}</label><label>Дата вручения${renderDatePicker('giftExchangeDate', '', todayInput())}</label></div>
      <div class="button-row"><button class="button button-primary" type="submit">Создать группу</button><button class="button button-quiet" type="button" id="cancel">Отмена</button></div></form>`;
  app.querySelector('#home').addEventListener('click', renderHome);
  app.querySelector('#cancel').addEventListener('click', renderHome);
  app.querySelector('#create-form').addEventListener('submit', async event => {
    event.preventDefault();
    if (!validateDatePickerForm(event.currentTarget)) return;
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
    const url = new URL(location.href);
    url.searchParams.set('group', groupId);
    url.searchParams.delete('invite');
    history.replaceState(null, '', url);
    renderGroup();
  } catch (error) {
    history.replaceState(null, '', '/');
    showError(error);
    await loadHome();
  }
}

function renderGroupHeader(group, summary) {
  const role = group.isOrganizer ? 'Организатор' : 'Участник';
  const missingDrawMembers = Math.max(0, 3 - group.members.length);
  const drawButton = group.isOrganizer && summary.status === 'waiting'
    ? `<div class="draw-action">
        <button class="button button-primary button-small" id="draw" ${missingDrawMembers ? 'disabled aria-describedby="draw-requirement"' : ''}>Провести жеребьёвку</button>
        ${missingDrawMembers ? `<span class="draw-requirement" id="draw-requirement">Для жеребьёвки нужно 3 участника. Добавьте ещё ${missingDrawMembers}.</span>` : ''}
      </div>`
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
  const memberRows = members.map(groupMember => {
    const avatarUrl = safeHttpUrl(groupMember.avatarUrl || '');
    return `<div class="member">
      <span class="avatar">${avatarUrl ? `<img src="${escapeHtml(avatarUrl)}" alt="" loading="lazy">` : escapeHtml(initials(groupMember.displayName))}</span>
      <span>${escapeHtml(groupMember.displayName)}</span>
      ${groupMember.isOrganizer ? '<span class="member-meta">организатор</span>' : ''}
    </div>`;
  }).join('');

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
        <label>Дата жеребьёвки${renderDatePicker('drawDate', dateInput(group.drawDate))}</label>
        <label>Дата вручения${renderDatePicker('giftExchangeDate', dateInput(group.giftExchangeDate))}</label>
      </div>
      <button class="button button-primary button-small" type="submit">Сохранить настройки</button>
    </form>
  </section>`;
}

function renderWishlistPanel() {
  return `<section class="panel">
    <div class="panel-title">
      <div><h2>Мой вишлист</h2><p class="section-subtitle">Его увидит только тот, кому вы выпадете после жеребьёвки.</p></div>
      <button id="wishlist-edit-toggle" class="button button-quiet button-small" type="button" disabled>Изменить</button>
    </div>
    <div id="wishlist-preview" class="wishlist-preview" aria-live="polite">Загружаем ваш вишлист…</div>
    <form id="wishlist-form" class="stack" hidden>
      <div id="wishlist-items"></div>
      <button type="button" class="button button-quiet button-small" id="add-wishlist">＋ Добавить пожелание</button>
      <label>Что точно не дарить<textarea name="doNotGift" maxlength="1000" placeholder="Например: сладости, ароматические свечи"></textarea></label>
      <div class="button-row">
        <button class="button button-primary" type="submit">Сохранить вишлист</button>
        <button class="button button-quiet" id="wishlist-cancel" type="button">Отмена</button>
      </div>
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
  const drawCompleted = ['drawn', 'completed'].includes(group.summary?.status);
  const canRevealPairs = drawCompleted
    && (group.pairsRevealed || new Date(group.giftExchangeDate).getTime() <= Date.now());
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
    <p class="eyebrow">Кому вы дарите</p>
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

function renderChatPanel(summary) {
  if (summary.status === 'waiting') return '';

  return `<section class="panel" id="chat-panel">
    <div class="panel-title"><div><h2>Анонимный чат</h2><p class="section-subtitle">Пишите своему Тайному Санте или получателю, не раскрывая имя.</p></div></div>
    <div id="chat-conversations" class="chat-conversation-list" aria-live="polite">Загружаем переписки…</div>
    <section id="chat-thread" class="chat-thread" hidden>
      <div class="panel-title"><h3 id="chat-title"></h3><button class="button button-quiet button-small" id="chat-refresh" type="button">Обновить</button></div>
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

function renderInviteCodePanel(group) {
  if (!group.isOrganizer) return '';

  const localhostQrHint = isLoopbackHost(location.hostname)
    ? '<p class="invite-help">Адрес localhost открывается только на этом компьютере. Чтобы пригласить с телефона, укажите IPv4-адрес компьютера (узнать его можно командой <code>ipconfig</code>); оба устройства должны быть в одной сети. Если ссылка не открывается, проверьте, разрешён ли доступ через брандмауэр Windows к порту 5019.</p>'
    : '';

  return `<section class="panel">
    <div class="panel-title"><h2>Приглашение</h2></div>
    <p class="eyebrow">Код группы</p>
    <p class="invite-code">${escapeHtml(group.inviteCode)}</p>
    <p class="muted small-copy">Скопируйте ссылку или покажите QR-код участникам.</p>
    ${localhostQrHint}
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

function buildInviteUrl(baseUrl, inviteCode) {
  const safeBaseUrl = safeHttpUrl(baseUrl);
  if (!safeBaseUrl) return '';

  const inviteUrl = new URL(safeBaseUrl);
  inviteUrl.pathname = '/';
  inviteUrl.search = '';
  inviteUrl.hash = '';
  inviteUrl.searchParams.set('invite', inviteCode);
  return inviteUrl.href;
}

async function updateInviteQr(groupId, inviteUrl) {
  releaseInviteQr();
  const requestId = inviteQrRequestId;
  const inviteQr = app.querySelector('#invite-qr');
  const status = app.querySelector('#invite-qr-status');
  if (!inviteQr || !status) return;

  inviteQr.hidden = true;
  status.hidden = false;
  status.classList.remove('invite-qr-error');
  status.textContent = 'Создаём QR-код…';

  try {
    const image = await api.inviteQr(groupId, inviteUrl);
    if (!inviteQr.isConnected || requestId !== inviteQrRequestId) return;
    inviteQrObjectUrl = URL.createObjectURL(image);
    inviteQr.src = inviteQrObjectUrl;
    inviteQr.hidden = false;
    status.hidden = true;
  } catch (error) {
    if (!inviteQr.isConnected || requestId !== inviteQrRequestId) return;
    status.textContent = `Не удалось создать QR-код: ${error.message}`;
    status.classList.add('invite-qr-error');
  }
}

function renderGroup() {
  releaseInviteQr();
  const group = activeGroup;
  const summary = group.summary || {};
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
        ${renderChatPanel(summary)}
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
      const inviteLink = app.querySelector('#invite-link-preview')?.href;
      if (!inviteLink) {
        toast('Сначала укажите корректный адрес сайта.');
        return;
      }
      try {
        await navigator.clipboard.writeText(inviteLink);
        toast('Ссылка скопирована.');
      } catch {
        toast(`Ссылка-приглашение: ${inviteLink}`);
      }
      button.closest('details')?.removeAttribute('open');
  }));
    const inviteBaseInput = app.querySelector('#invite-base-url');
    const inviteLinkPreview = app.querySelector('#invite-link-preview');
    if (inviteBaseInput && inviteLinkPreview) {
      inviteBaseInput.value = inviteBaseUrl;
      const updateInvite = () => {
        const inviteLink = buildInviteUrl(inviteBaseInput.value.trim(), group.inviteCode);
        if (!inviteLink) {
          inviteLinkPreview.removeAttribute('href');
          inviteLinkPreview.textContent = 'Введите полный адрес, начинающийся с http:// или https://';
          inviteLinkPreview.classList.add('invite-link-error');
          app.querySelector('#copy-invite').disabled = true;
          app.querySelectorAll('[data-copy-invite]').forEach(button => { button.disabled = true; });
          releaseInviteQr();
          const status = app.querySelector('#invite-qr-status');
          if (status) {
            status.hidden = false;
            status.textContent = 'Укажите корректный адрес, чтобы создать QR-код.';
          }
          return;
        }

        inviteBaseUrl = new URL(inviteLink).origin;
        localStorage.setItem(INVITE_BASE_URL_KEY, inviteBaseUrl);
        inviteBaseInput.value = inviteBaseUrl;
        inviteLinkPreview.href = inviteLink;
        inviteLinkPreview.textContent = inviteLink;
        inviteLinkPreview.classList.remove('invite-link-error');
        app.querySelector('#copy-invite').disabled = false;
        app.querySelectorAll('[data-copy-invite]').forEach(button => { button.disabled = false; });
        updateInviteQr(group.id, inviteLink);
      };

      inviteBaseInput.addEventListener('change', updateInvite);
      inviteBaseInput.addEventListener('keydown', event => {
        if (event.key === 'Enter') {
          event.preventDefault();
          updateInvite();
        }
      });
      updateInvite();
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
    if (!validateDatePickerForm(event.currentTarget)) return;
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
  setupChat(group);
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

async function setupChat(group) {
  const conversationsList = app.querySelector('#chat-conversations');
  if (!conversationsList) return;

  activeChatConversation = null;
  chatConversations = [];
  conversationsList.addEventListener('click', async event => {
    const button = event.target.closest('[data-chat-assignment]');
    if (!button) return;
    const conversation = chatConversations.find(item => item.assignmentId === button.dataset.chatAssignment);
    if (!conversation) return;

    try {
      await runButtonAction(button, () => openChatConversation(group, conversation));
    } catch (error) {
      showError(error);
    }
  });
  app.querySelector('#chat-refresh').addEventListener('click', async event => {
    if (!activeChatConversation) return;
    try {
      await runButtonAction(event.currentTarget, () => openChatConversation(group, activeChatConversation));
    } catch (error) {
      showError(error);
    }
  });
  app.querySelector('#chat-form').addEventListener('submit', async event => {
    event.preventDefault();
    if (!activeChatConversation) return;
    const form = event.currentTarget;
    const messageInput = form.elements.text;
    const submitButton = form.querySelector('button[type="submit"]');
    if (submitButton.disabled) return;

    try {
      await runButtonAction(submitButton, async () => {
        await api.sendChatMessage(group.id, activeChatConversation.assignmentId, messageInput.value);
        messageInput.value = '';
        await openChatConversation(group, activeChatConversation);
        await loadChatConversations(group);
      });
    } catch (error) {
      app.querySelector('#chat-error').textContent = error.message;
    }
  });
  const messageInput = app.querySelector('#chat-message-input');
  messageInput.addEventListener('keydown', event => {
    if (event.key !== 'Enter' || event.shiftKey || event.isComposing || !messageInput.value.trim()) return;
    event.preventDefault();
    app.querySelector('#chat-form').requestSubmit();
  });
  await loadChatConversations(group);
}

async function loadChatConversations(group) {
  const list = app.querySelector('#chat-conversations');
  if (!list) return;
  try {
    chatConversations = await api.chatConversations(group.id);
    if (activeGroup?.id !== group.id || !list.isConnected) return;
    list.innerHTML = chatConversations.length
      ? chatConversations.map(conversation => `
        <button class="chat-conversation" type="button" data-chat-assignment="${escapeHtml(conversation.assignmentId)}">
          <span class="chat-conversation-copy"><strong>${escapeHtml(conversation.title)}</strong><span>${escapeHtml(conversation.lastMessage || 'Переписка пока пустая')}</span></span>
          <span aria-hidden="true">›</span>
        </button>`).join('')
      : '<p class="chat-empty muted small-copy">Нет активных переписок в этой группе.</p>';
  } catch (error) {
    if (list.isConnected) list.innerHTML = `<p class="notification-error">${escapeHtml(error.message)}</p>`;
  }
}

async function openChatConversation(group, conversation) {
  const messages = await api.chatMessages(group.id, conversation.assignmentId);
  if (activeGroup?.id !== group.id) return;
  activeChatConversation = conversation;
  const thread = app.querySelector('#chat-thread');
  app.querySelector('#chat-title').textContent = conversation.title;
  app.querySelector('#chat-error').textContent = '';
  app.querySelector('#chat-messages').innerHTML = messages.length
    ? messages.map(message => `
      <article class="chat-message ${message.isMine ? 'chat-message-mine' : 'chat-message-other'}">
        <p class="chat-message-author">${message.isMine ? 'Вы' : conversation.isGiver ? 'Получатель' : 'Тайный Санта'}</p>
        <p>${escapeHtml(message.text)}</p>
        <time datetime="${escapeHtml(message.createdAtUtc)}">${escapeHtml(formatDate(message.createdAtUtc))}</time>
      </article>`).join('')
    : '<p class="chat-empty muted small-copy">Начните переписку с короткого приветствия.</p>';
  thread.hidden = false;
  app.querySelector('#chat-message-input').focus();
}

function setupWishlist() {
  const list = app.querySelector('#wishlist-items');
  const wishlistForm = app.querySelector('#wishlist-form');
  const wishlistPreview = app.querySelector('#wishlist-preview');
  const editButton = app.querySelector('#wishlist-edit-toggle');
  let savedWishlist = { items: [], doNotGift: '' };
  const setFormDisabled = disabled => wishlistForm.querySelectorAll('input, textarea, button').forEach(control => {
    control.disabled = disabled;
  });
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
  const fillWishlistForm = wishlist => {
    list.replaceChildren();
    if (wishlist.items.length) wishlist.items.forEach(addWishlistItem);
    else addWishlistItem();
    wishlistForm.elements.doNotGift.value = wishlist.doNotGift || '';
  };
  const closeEditor = () => {
    fillWishlistForm(savedWishlist);
    wishlistForm.hidden = true;
    editButton.disabled = false;
    editButton.textContent = savedWishlist.items.length || savedWishlist.doNotGift ? 'Изменить' : 'Добавить пожелания';
  };

  setFormDisabled(true);
  app.querySelector('#add-wishlist').addEventListener('click', () => addWishlistItem());
  editButton.addEventListener('click', () => {
    wishlistForm.hidden = false;
    editButton.disabled = true;
    wishlistForm.querySelector('[name="itemName"]')?.focus();
  });
  app.querySelector('#wishlist-cancel').addEventListener('click', closeEditor);
  api.getWishlist(activeGroup.id).then(loadedWishlist => {
    savedWishlist = { items: loadedWishlist.items || [], doNotGift: loadedWishlist.doNotGift || '' };
    fillWishlistForm(savedWishlist);
    wishlistPreview.innerHTML = renderWishlistPreview(savedWishlist);
    editButton.disabled = false;
    editButton.textContent = savedWishlist.items.length || savedWishlist.doNotGift ? 'Изменить' : 'Добавить пожелания';
    setFormDisabled(false);
  }).catch(error => {
    wishlistPreview.textContent = `Не удалось загрузить вишлист: ${error.message}`;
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
        savedWishlist = { items: wishlistItems, doNotGift };
        wishlistPreview.innerHTML = renderWishlistPreview(savedWishlist);
        closeEditor();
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
    panel.innerHTML = `<span class="recipient-gift">🎁</span><p class="eyebrow">Ваш получатель</p><h2>${escapeHtml(recipient.displayName)}</h2>${recipient.avatarUrl ? `<img src="${escapeHtml(recipient.avatarUrl)}" alt="" width="52" height="52" class="recipient-avatar">` : ''}
      ${recipient.doNotGift ? `<div class="wishlist-avoid"><span>Пожалуйста, не дарите</span><p>${escapeHtml(recipient.doNotGift)}</p></div>` : ''}
      <div class="divider"></div><p class="eyebrow">Его пожелания</p><div class="wishlist-list">${recipient.wishlist.length ? recipient.wishlist.map(renderWishlistItem).join('') : '<span class="muted small-copy">Участник пока не добавил пожеланий.</span>'}</div>`;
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
document.querySelector('#notifications-open').addEventListener('click', openNotifications);
document.querySelector('#profile-open').addEventListener('click', async event => {
  try {
    await runButtonAction(event.currentTarget, async () => openProfile(await api.me()));
  } catch (error) { showError(error); }
});
document.querySelector('#logout').addEventListener('click', () => {
  saveConnection(connectionSettings().baseUrl, '');
  history.replaceState(null, '', '/');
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
