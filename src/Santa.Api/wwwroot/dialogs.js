import { santaApi, clearAccessToken } from './api.js';
import {
  bindAvatarFallbacks,
  escapeHtml,
  extractInviteCode,
  formatRuDate,
  getInitial,
  parseSafeHttpUrl,
  runWithBusyButton,
  showErrorToast,
  showToast
} from './ui.js';

function createModalDialog(extraClassName, innerHtml) {
  const dialog = document.createElement('dialog');
  dialog.className = ['dialog', extraClassName].filter(Boolean).join(' ');
  dialog.innerHTML = innerHtml;
  document.body.append(dialog);
  dialog.showModal();
  dialog.querySelectorAll('[data-close]').forEach(button => {
    button.addEventListener('click', () => dialog.close());
  });
  dialog.addEventListener('close', () => dialog.remove());
  return dialog;
}

function renderNotificationItems(container, notifications) {
  if (!notifications.length) {
    container.innerHTML = '<div class="notification-empty"><span aria-hidden="true">✦</span><h3>Пока всё спокойно</h3><p>Здесь появятся новости о ваших группах.</p></div>';
    return;
  }

  container.innerHTML = notifications.map(notification => `
    <article
      class="notification-card notification-card-clickable ${notification.isRead ? '' : 'notification-unread'}"
      data-notification-group-name="${escapeHtml(notification.groupName || '')}"
      data-notification-unread-id="${notification.isRead ? '' : escapeHtml(notification.id)}"
    >
      <div class="notification-card-heading">
        <div>
          <p class="eyebrow">${escapeHtml(notification.groupName)}</p>
          <h3>${escapeHtml(notification.title)}</h3>
        </div>
        ${notification.isRead ? '' : '<span class="notification-dot" aria-label="Новое"></span>'}
      </div>
      <p>${escapeHtml(notification.message)}</p>
      <div class="notification-card-footer">
        <time datetime="${escapeHtml(notification.createdAtUtc)}">${escapeHtml(formatRuDate(notification.createdAtUtc))}</time>
        ${notification.isRead ? '' : `<button class="button button-quiet button-small" type="button" data-mark-notification="${escapeHtml(notification.id)}">Понятно</button>`}
      </div>
    </article>`).join('');
}

export async function openNotificationsDialog({ onOpenGroupByName, onUnreadChanged }) {
  const dialog = createModalDialog('notification-dialog', `
    <section class="dialog-card">
      <div class="dialog-heading">
        <div><p class="eyebrow">Ваши группы</p><h2>Уведомления</h2></div>
        <div class="button-row">
          <button class="button button-quiet button-small" id="notifications-refresh" type="button">Обновить</button>
          <button class="icon-button" type="button" data-close aria-label="Закрыть">×</button>
        </div>
      </div>
      <div class="email-test-row">
        <p class="muted small-copy">Письмо отправится на email вашего аккаунта.</p>
        <button class="button button-quiet button-small" id="email-test" type="button">Отправить тестовое письмо</button>
      </div>
      <p id="email-test-status" class="small-copy" role="status" aria-live="polite"></p>
      <div id="notification-list" class="notification-list"><p class="muted small-copy">Загружаем уведомления…</p></div>
    </section>`);

  const listElement = dialog.querySelector('#notification-list');

  const reloadList = async () => {
    const notifications = await santaApi.listNotifications();
    renderNotificationItems(listElement, notifications);
    await onUnreadChanged();
  };

  dialog.querySelector('#notifications-refresh').addEventListener('click', async event => {
    try {
      await runWithBusyButton(event.currentTarget, reloadList);
    } catch (error) {
      showErrorToast(error);
    }
  });

  dialog.querySelector('#email-test').addEventListener('click', async event => {
    const statusElement = dialog.querySelector('#email-test-status');
    statusElement.textContent = '';
    try {
      await runWithBusyButton(event.currentTarget, async () => {
        const result = await santaApi.sendTestEmail();
        statusElement.textContent = `${result.message} Проверьте входящие и папку «Спам».`;
      });
    } catch (error) {
      statusElement.textContent = error.message;
    }
  });

  listElement.addEventListener('click', async event => {
    const markReadButton = event.target.closest('[data-mark-notification]');
    if (markReadButton) {
      try {
        await runWithBusyButton(markReadButton, async () => {
          await santaApi.markNotificationRead(markReadButton.dataset.markNotification);
          await reloadList();
        });
      } catch (error) {
        showErrorToast(error);
      }
      return;
    }

    const card = event.target.closest('[data-notification-group-name]');
    if (!card) return;

    try {
      if (card.dataset.notificationUnreadId) {
        await santaApi.markNotificationRead(card.dataset.notificationUnreadId);
        await onUnreadChanged();
      }
      const groupName = card.dataset.notificationGroupName;
      dialog.close();
      await onOpenGroupByName(groupName);
    } catch (error) {
      showErrorToast(error);
    }
  });

  try {
    await reloadList();
  } catch (error) {
    listElement.innerHTML = `<p class="notification-error">${escapeHtml(error.message)}</p>`;
  }
}

export function openProfileDialog(profile, { onProfileUpdated, onAccountDeleted }) {
  const safeAvatar = parseSafeHttpUrl(profile.avatarUrl || '');
  const initial = escapeHtml(getInitial(profile.displayName));
  const avatarContent = safeAvatar
    ? `<img src="${escapeHtml(safeAvatar)}" alt="" data-avatar-fallback="${initial}">`
    : initial;

  const accountIdentityMarkup = profile.isTelegramOnly
    ? '<div><dt>Способ входа</dt><dd>Через Telegram-бота</dd></div>'
    : `<div><dt>Email</dt><dd>${escapeHtml(profile.email)}</dd></div>`;

  const canUnlinkTelegram = profile.telegramLinked && !profile.isTelegramOnly;
  const telegramStatusLabel = profile.telegramLinked ? 'Telegram привязан' : 'Telegram не привязан';
  const showTelegramControls = Boolean(profile.telegramConfigured || profile.telegramLinked);
  const telegramSectionMarkup = showTelegramControls
    ? `<div class="telegram-profile-box">
        <div class="telegram-profile-header">
          <strong>${telegramStatusLabel}</strong>
          <div class="button-row">
            <button class="button button-quiet button-small" id="telegram-link-open" type="button">${profile.telegramLinked ? 'Обновить привязку' : 'Привязать Telegram'}</button>
            ${canUnlinkTelegram ? '<button class="button button-quiet button-small" id="telegram-unlink" type="button">Отвязать</button>' : ''}
          </div>
        </div>
        <div class="muted small-copy" id="telegram-link-status">Получайте уведомления о жеребьёвке и сообщениях прямо в Telegram.</div>
      </div>`
    : `<div class="telegram-profile-box">
        <strong>Telegram-уведомления</strong>
        <div class="muted small-copy">Чтобы включить бота, добавьте переменную <code>TELEGRAM_BOT_TOKEN</code> в настройки сервера.</div>
      </div>`;

  const dialog = createModalDialog('profile-dialog', `
    <section class="dialog-card">
      <div class="dialog-heading">
        <div class="profile-heading">
          <span class="profile-avatar" id="profile-avatar-preview" aria-hidden="true">${avatarContent}</span>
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
      <dl class="profile-details">${accountIdentityMarkup}</dl>
      ${telegramSectionMarkup}
      <p class="muted small-copy">Участники группы видят только ваше имя и аватар.</p>
      <div class="profile-actions">
        <button class="button button-danger button-small" id="account-delete-open" type="button">Удалить аккаунт</button>
      </div>
    </section>`);

  bindAvatarFallbacks(dialog);

  const profileForm = dialog.querySelector('#profile-form');
  const updateAvatarPreview = () => {
    const preview = dialog.querySelector('#profile-avatar-preview');
    const previewUrl = parseSafeHttpUrl(profileForm.elements.avatarUrl.value.trim());
    const fallback = escapeHtml(getInitial(profileForm.elements.displayName.value));
    preview.innerHTML = previewUrl
      ? `<img src="${escapeHtml(previewUrl)}" alt="" data-avatar-fallback="${fallback}">`
      : fallback;
    bindAvatarFallbacks(preview);
  };

  profileForm.elements.avatarUrl.addEventListener('input', updateAvatarPreview);
  profileForm.elements.displayName.addEventListener('input', updateAvatarPreview);

  profileForm.addEventListener('submit', async event => {
    event.preventDefault();
    const submitButton = profileForm.querySelector('button[type="submit"]');
    try {
      await runWithBusyButton(submitButton, async () => {
        const updatedProfile = await santaApi.updateProfile({
          displayName: profileForm.elements.displayName.value.trim(),
          avatarUrl: profileForm.elements.avatarUrl.value.trim() || null
        });
        dialog.close();
        await onProfileUpdated(updatedProfile);
        showToast('Профиль обновлён.');
      });
    } catch (error) {
      dialog.querySelector('#profile-error').textContent = error.message;
    }
  });

  dialog.querySelector('#telegram-link-open')?.addEventListener('click', async event => {
    const statusBox = dialog.querySelector('#telegram-link-status');
    try {
      await runWithBusyButton(event.currentTarget, async () => {
        const link = await santaApi.createTelegramLinkCode();
        const safeDeepLink = parseSafeHttpUrl(link.deepLink || '');
        const botLabel = link.botUsername ? `@${escapeHtml(link.botUsername)}` : 'Telegram-бота';
        if (safeDeepLink) {
          statusBox.innerHTML = `
            <a class="button button-primary button-small" href="${escapeHtml(safeDeepLink)}" target="_blank" rel="noopener noreferrer">Открыть ${botLabel} и привязать ↗</a>
            <p class="small-copy telegram-code-hint">Если бот уже открыт, отправьте ему команду <code>/start ${escapeHtml(link.code)}</code> (код действует 15 минут).</p>`;
        } else {
          statusBox.innerHTML = `<p class="small-copy telegram-code-hint">Отправьте ${botLabel} команду <code>/start ${escapeHtml(link.code)}</code> (код действует 15 минут).</p>`;
        }
      });
    } catch (error) {
      statusBox.textContent = error.message;
    }
  });

  dialog.querySelector('#telegram-unlink')?.addEventListener('click', async event => {
    const statusBox = dialog.querySelector('#telegram-link-status');
    try {
      await runWithBusyButton(event.currentTarget, async () => {
        await santaApi.unlinkTelegram();
        const refreshedProfile = await santaApi.getProfile();
        dialog.close();
        await onProfileUpdated(refreshedProfile);
        showToast('Telegram отвязан.');
      });
    } catch (error) {
      statusBox.textContent = error.message;
    }
  });

  dialog.querySelector('#account-delete-open').addEventListener('click', async event => {
    try {
      await runWithBusyButton(event.currentTarget, async () => {
        dialog.close();
        await openAccountDeletionDialog({ onAccountDeleted });
      });
    } catch (error) {
      showErrorToast(error);
    }
  });
}

async function openAccountDeletionDialog({ onAccountDeleted }) {
  const impact = await santaApi.getDeletionImpact();
  const preservedGroups = impact.groups.filter(group => group.willBePreserved);
  const removedGroups = impact.groups.filter(group => group.isOrganizer && !group.willBePreserved);

  const transferFields = preservedGroups.map(group => `
    <label>${escapeHtml(group.name)} · обмен ${escapeHtml(formatRuDate(group.giftExchangeDate))}
      <select name="successor" data-transfer-group="${escapeHtml(group.id)}" required>
        <option value="">Выберите нового организатора</option>
        ${group.eligibleSuccessors.map(candidate => `<option value="${escapeHtml(candidate.userId)}">${escapeHtml(candidate.displayName)}</option>`).join('')}
      </select>
    </label>`).join('');

  const dialog = createModalDialog('account-delete-dialog', `
    <form class="dialog-card" id="account-delete-form">
      <div class="dialog-heading">
        <div><p class="eyebrow">Подтвердите действие</p><h2>Удалить аккаунт?</h2></div>
        <button class="icon-button" type="button" data-close aria-label="Закрыть">×</button>
      </div>
      <p class="muted small-copy">Это действие нельзя отменить. ${impact.groups.length ? 'Участники ваших групп получат уведомление.' : 'Вы не состоите в группах.'}</p>
      ${preservedGroups.length ? `<div class="account-delete-section"><h3>Эти группы сохранятся</h3><p class="muted small-copy">До обмена меньше недели. Выберите нового организатора для каждой группы. Если жеребьёвка уже прошла, запись о вас останется обезличенной, чтобы не ломать пары.</p>${transferFields}</div>` : ''}
      ${removedGroups.length ? `<div class="account-delete-section"><h3>Эти группы будут закрыты</h3><ul>${removedGroups.map(group => `<li>${escapeHtml(group.name)} · обмен ${escapeHtml(formatRuDate(group.giftExchangeDate))}</li>`).join('')}</ul></div>` : ''}
      <p class="notification-error" id="account-delete-error" role="alert"></p>
      <div class="button-row">
        <button class="button button-quiet" type="button" data-close>Отмена</button>
        <button class="button button-danger" type="submit">Удалить аккаунт</button>
      </div>
    </form>`);

  dialog.querySelector('form').addEventListener('submit', async event => {
    event.preventDefault();
    const organizerTransfers = [...dialog.querySelectorAll('[data-transfer-group]')].map(select => ({
      groupId: select.dataset.transferGroup,
      newOrganizerUserId: select.value
    }));

    const submitButton = event.currentTarget.querySelector('button[type="submit"]');
    try {
      await runWithBusyButton(submitButton, async () => {
        await santaApi.deleteAccount({ organizerTransfers });
        clearAccessToken();
        dialog.close();
        onAccountDeleted();
        showToast('Аккаунт удалён.');
      });
    } catch (error) {
      dialog.querySelector('#account-delete-error').textContent = error.message;
    }
  });
}

export function openJoinGroupDialog({ initialInviteCode = '', defaultDisplayName = '', onJoined }) {
  const dialog = createModalDialog('', `
    <form class="dialog-card" id="join-form">
      <div class="dialog-heading">
        <div><p class="eyebrow">Вас пригласили</p><h2>Вступить в группу</h2></div>
        <button class="icon-button" type="button" data-close aria-label="Закрыть">×</button>
      </div>
      <label>Код или ссылка приглашения
        <input name="inviteCode" required value="${escapeHtml(initialInviteCode)}" autocomplete="off" placeholder="Например, 323DC9B84BFD7B6A">
      </label>
      <label>Ваше имя в группе
        <input name="displayName" required minlength="2" maxlength="80" value="${escapeHtml(defaultDisplayName)}" placeholder="Как вас будут видеть участники">
      </label>
      <div class="button-row">
        <button class="button button-primary" type="submit">Присоединиться</button>
      </div>
    </form>`);

  dialog.querySelector('form').addEventListener('submit', async event => {
    event.preventDefault();
    const formData = new FormData(event.currentTarget);
    const submitButton = event.currentTarget.querySelector('button[type="submit"]');

    try {
      await runWithBusyButton(submitButton, async () => {
        const joinedGroup = await santaApi.joinGroup({
          inviteCode: extractInviteCode(formData.get('inviteCode')),
          displayName: String(formData.get('displayName')).trim()
        });
        dialog.close();
        showToast('Вы присоединились к группе.');
        await onJoined(joinedGroup.id);
      });
    } catch (error) {
      showErrorToast(error);
    }
  });
}
