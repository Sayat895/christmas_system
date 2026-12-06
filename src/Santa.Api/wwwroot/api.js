const API_BASE_STORAGE_KEY = 'santa.apiBase';
export const ACCESS_TOKEN_STORAGE_KEY = 'santa.authToken';

const isLoopbackHost = host => ['localhost', '127.0.0.1', '[::1]'].includes(host);

function resolveApiBaseUrl() {
  const configuredBaseUrl = localStorage.getItem(API_BASE_STORAGE_KEY);
  if (!configuredBaseUrl) return window.location.origin;

  try {
    const configuredHost = new URL(configuredBaseUrl, window.location.origin).hostname;
    // Сбрасываем сохранённый localhost, если пользователь открыл опубликованный сайт или LAN-адрес с телефона.
    if (isLoopbackHost(configuredHost) && !isLoopbackHost(window.location.hostname)) {
      localStorage.removeItem(API_BASE_STORAGE_KEY);
      return window.location.origin;
    }
  } catch {
    // Оставляем введённое значение, чтобы пользователь увидел понятную ошибку подключения.
  }

  return configuredBaseUrl.replace(/\/$/, '');
}

function extractProblemMessage(problem, status, method, path) {
  const firstValidationError = problem?.errors
    ? Object.values(problem.errors).flat()[0]
    : null;

  if (status === 401) {
    return problem?.detail || 'Сессия истекла. Войдите снова.';
  }
  if (status === 403) {
    return problem?.detail || 'У вас нет доступа к этому действию.';
  }
  if (status === 404) {
    return problem?.detail || problem?.title || 'Ресурс не найден.';
  }

  return problem?.detail || firstValidationError || problem?.message || problem?.title || `Ошибка сервера (${status}, ${method} ${path}).`;
}

export async function apiRequest(path, options = {}) {
  const { accept, responseType, ...fetchOptions } = options;
  const headers = new Headers(fetchOptions.headers || {});
  headers.set('Accept', accept || 'application/json');

  if (fetchOptions.body !== undefined) {
    headers.set('Content-Type', 'application/json');
  }

  const accessToken = localStorage.getItem(ACCESS_TOKEN_STORAGE_KEY);
  if (accessToken) {
    headers.set('Authorization', `Bearer ${accessToken}`);
  }

  let response;
  try {
    response = await fetch(`${resolveApiBaseUrl()}${path}`, { ...fetchOptions, headers });
  } catch {
    throw new Error('Не удалось связаться с сервером. Проверьте подключение к сети и адрес API.');
  }

  if (!response.ok) {
    let problem = null;
    try {
      problem = await response.json();
    } catch {
      // Пустое или не-JSON тело ошибки обрабатывается стандартным сообщением по HTTP-коду.
    }

    const method = fetchOptions.method || 'GET';
    const error = new Error(extractProblemMessage(problem, response.status, method, path));
    error.status = response.status;
    throw error;
  }

  if (response.status === 204) return null;
  if (responseType === 'blob') return response.blob();
  return response.json();
}

export const santaApi = {
  register: credentials => apiRequest('/api/auth/register', {
    method: 'POST',
    body: JSON.stringify(credentials)
  }),
  login: credentials => apiRequest('/api/auth/login', {
    method: 'POST',
    body: JSON.stringify(credentials)
  }),
  getTelegramBotInfo: () => apiRequest('/api/auth/telegram/bot-info'),
  exchangeTelegramWebLogin: code => apiRequest('/api/auth/telegram/web-login', {
    method: 'POST',
    body: JSON.stringify({ code })
  }),
  getProfile: () => apiRequest('/api/auth/me'),
  updateProfile: profile => apiRequest('/api/auth/me', {
    method: 'PUT',
    body: JSON.stringify(profile)
  }),
  createTelegramLinkCode: () => apiRequest('/api/auth/telegram/link-code', {
    method: 'POST'
  }),
  unlinkTelegram: () => apiRequest('/api/auth/telegram', {
    method: 'DELETE'
  }),
  getDeletionImpact: () => apiRequest('/api/auth/me/deletion-impact'),
  deleteAccount: payload => apiRequest('/api/auth/me', {
    method: 'DELETE',
    body: JSON.stringify(payload)
  }),

  listNotifications: () => apiRequest('/api/notifications'),
  getUnreadNotificationCount: () => apiRequest('/api/notifications/unread-count'),
  markNotificationRead: notificationId => apiRequest(`/api/notifications/${notificationId}/read`, {
    method: 'PUT'
  }),
  sendTestEmail: () => apiRequest('/api/notifications/test-email', { method: 'POST' }),

  listGroups: () => apiRequest('/api/groups'),
  getGroupDetails: groupId => apiRequest(`/api/groups/${groupId}`),
  createGroup: payload => apiRequest('/api/groups', {
    method: 'POST',
    body: JSON.stringify(payload)
  }),
  updateGroup: (groupId, payload) => apiRequest(`/api/groups/${groupId}`, {
    method: 'PUT',
    body: JSON.stringify(payload)
  }),
  deleteGroup: groupId => apiRequest(`/api/groups/${groupId}`, { method: 'DELETE' }),
  leaveGroup: groupId => apiRequest(`/api/groups/${groupId}/membership`, { method: 'DELETE' }),
  joinGroup: payload => apiRequest('/api/groups/join', {
    method: 'POST',
    body: JSON.stringify(payload)
  }),
  fetchInviteQr: (groupId, inviteUrl) => apiRequest(
    `/api/groups/${groupId}/invite-qr?url=${encodeURIComponent(inviteUrl)}`,
    { accept: 'image/svg+xml', responseType: 'blob' }
  ),
  runDraw: groupId => apiRequest(`/api/groups/${groupId}/draw`, { method: 'POST' }),
  getRecipient: groupId => apiRequest(`/api/groups/${groupId}/recipient`),

  listChatConversations: groupId => apiRequest(`/api/groups/${groupId}/chat`),
  listChatMessages: (groupId, assignmentId) => apiRequest(`/api/groups/${groupId}/chat/${assignmentId}/messages`),
  sendChatMessage: (groupId, assignmentId, text) => apiRequest(`/api/groups/${groupId}/chat/${assignmentId}/messages`, {
    method: 'POST',
    body: JSON.stringify({ text })
  }),

  getWishlist: groupId => apiRequest(`/api/groups/${groupId}/wishlist`),
  saveWishlist: (groupId, payload) => apiRequest(`/api/groups/${groupId}/wishlist`, {
    method: 'PUT',
    body: JSON.stringify(payload)
  }),

  addExclusion: (groupId, payload) => apiRequest(`/api/groups/${groupId}/exclusions`, {
    method: 'POST',
    body: JSON.stringify(payload)
  }),
  removeExclusion: (groupId, exclusionId) => apiRequest(`/api/groups/${groupId}/exclusions/${exclusionId}`, {
    method: 'DELETE'
  }),

  markGiftPurchased: groupId => apiRequest(`/api/groups/${groupId}/gift-purchased`, { method: 'PUT' }),
  markGiftReceived: groupId => apiRequest(`/api/groups/${groupId}/gift-received`, { method: 'PUT' }),
  getGiftProgress: groupId => apiRequest(`/api/groups/${groupId}/progress`),
  getRevealedPairs: groupId => apiRequest(`/api/groups/${groupId}/reveal`),
  setPairsRevealed: (groupId, revealed) => apiRequest(`/api/groups/${groupId}/reveal`, {
    method: 'PUT',
    body: JSON.stringify(revealed)
  })
};

export function saveSession(apiBaseUrl, accessToken) {
  if (apiBaseUrl) localStorage.setItem(API_BASE_STORAGE_KEY, apiBaseUrl.replace(/\/$/, ''));
  else localStorage.removeItem(API_BASE_STORAGE_KEY);

  if (accessToken) localStorage.setItem(ACCESS_TOKEN_STORAGE_KEY, accessToken);
  else localStorage.removeItem(ACCESS_TOKEN_STORAGE_KEY);
}

export function clearAccessToken() {
  localStorage.removeItem(ACCESS_TOKEN_STORAGE_KEY);
}

export function loadSession() {
  return {
    baseUrl: localStorage.getItem(API_BASE_STORAGE_KEY) || '',
    token: localStorage.getItem(ACCESS_TOKEN_STORAGE_KEY) || ''
  };
}
