const HTML_ESCAPES = {
  '&': '&amp;',
  '<': '&lt;',
  '>': '&gt;',
  '"': '&quot;',
  "'": '&#39;'
};

const ruDateFormatter = new Intl.DateTimeFormat('ru-RU', {
  day: 'numeric',
  month: 'long',
  year: 'numeric'
});

const ruUtcDateFormatter = new Intl.DateTimeFormat('ru-RU', {
  day: 'numeric',
  month: 'long',
  year: 'numeric',
  timeZone: 'UTC'
});

const budgetFormatter = new Intl.NumberFormat('ru-RU', {
  maximumFractionDigits: 2
});

let toastHideTimer = null;

export function escapeHtml(value = '') {
  return String(value).replace(/[&<>"']/g, char => HTML_ESCAPES[char]);
}

export function formatRuDate(value) {
  return ruDateFormatter.format(new Date(value));
}

export function formatBudget(amount) {
  const numeric = Number(amount);
  return Number.isFinite(numeric) ? budgetFormatter.format(numeric) : String(amount ?? '');
}

export function todayDateKey() {
  return new Date(Date.now() - new Date().getTimezoneOffset() * 60_000).toISOString().slice(0, 10);
}

export function toDateKey(isoDateValue) {
  return new Date(isoDateValue).toISOString().slice(0, 10);
}

export function formatUtcDateKey(date) {
  return [
    date.getUTCFullYear(),
    String(date.getUTCMonth() + 1).padStart(2, '0'),
    String(date.getUTCDate()).padStart(2, '0')
  ].join('-');
}

export function parseDateKeyUtc(dateKey) {
  const [year, month, day] = dateKey.split('-').map(Number);
  return new Date(Date.UTC(year, month - 1, day));
}

export function formatDateKeyRu(dateKey) {
  return ruUtcDateFormatter.format(parseDateKeyUtc(dateKey));
}

// Храним выбранную календарную дату в 12:00 UTC, чтобы смещение часовых поясов не сдвигало день.
export function toUtcNoonIso(dateKey) {
  return `${dateKey}T12:00:00.000Z`;
}

export function getInitial(name) {
  return (name || 'С').trim().slice(0, 1).toLocaleUpperCase('ru-RU');
}

export function isLoopbackHost(host) {
  return ['localhost', '127.0.0.1', '[::1]'].includes(host);
}

export function parseSafeHttpUrl(rawUrl) {
  if (!rawUrl) return '';
  try {
    const parsed = new URL(rawUrl);
    return parsed.protocol === 'http:' || parsed.protocol === 'https:' ? parsed.href : '';
  } catch {
    return '';
  }
}

export function extractInviteCode(rawValue) {
  const trimmed = String(rawValue || '').trim();
  if (!trimmed) return '';

  try {
    const parsed = new URL(trimmed);
    const codeFromUrl = parsed.searchParams.get('invite');
    if (codeFromUrl) return codeFromUrl.trim().toUpperCase();
  } catch {
    // Пользователь ввёл сам код приглашения, а не полную ссылку.
  }

  return trimmed.toUpperCase();
}

export function formatGroupCountLabel(count) {
  const mod10 = count % 10;
  const mod100 = count % 100;
  if (mod10 === 1 && mod100 !== 11) return `${count} группа`;
  if (mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14)) return `${count} группы`;
  return `${count} групп`;
}

export function showToast(message) {
  const toastElement = document.querySelector('#toast');
  if (!toastElement) return;

  toastElement.textContent = message;
  toastElement.classList.add('visible');
  clearTimeout(toastHideTimer);
  toastHideTimer = setTimeout(() => toastElement.classList.remove('visible'), 3200);
}

export function showErrorToast(error) {
  showToast(error instanceof Error ? error.message : 'Не удалось выполнить действие.');
}

export async function runWithBusyButton(button, operation) {
  if (!button || button.disabled) return;
  button.disabled = true;
  try {
    await operation();
  } finally {
    button.disabled = false;
  }
}

export function bindAvatarFallbacks(container) {
  container.querySelectorAll('img[data-avatar-fallback]').forEach(image => {
    image.addEventListener('error', () => {
      const fallbackText = image.dataset.avatarFallback || 'С';
      image.replaceWith(document.createTextNode(fallbackText));
    }, { once: true });
  });
}
