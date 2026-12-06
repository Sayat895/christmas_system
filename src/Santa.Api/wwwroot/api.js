const API_BASE_KEY = 'santa.apiBase';
const ACCESS_TOKEN_KEY = 'santa.authToken';

const isLoopbackHost = host => ['localhost', '127.0.0.1', '[::1]'].includes(host);

function resolveApiBaseUrl() {
  const configuredApiBase = localStorage.getItem(API_BASE_KEY);
  if (!configuredApiBase) return window.location.origin;

  let configuredHost;
  try {
    configuredHost = new URL(configuredApiBase, window.location.origin).hostname;
  } catch {
    return configuredApiBase.replace(/\/$/, '');
  }

  if (isLoopbackHost(configuredHost) && !isLoopbackHost(window.location.hostname)) {
    localStorage.removeItem(API_BASE_KEY);
    return window.location.origin;
  }

  return configuredApiBase.replace(/\/$/, '');
}

export async function request(path, options = {}) {
  const { accept, responseType, ...fetchOptions } = options;
  const headers = new Headers(fetchOptions.headers || {});
  headers.set('Accept', accept || 'application/json');
  if (fetchOptions.body !== undefined) headers.set('Content-Type', 'application/json');
  const accessToken = localStorage.getItem(ACCESS_TOKEN_KEY);
  if (accessToken) headers.set('Authorization', `Bearer ${accessToken}`);

  let response;
  try {
    response = await fetch(`${resolveApiBaseUrl()}${path}`, { ...fetchOptions, headers });
  } catch {
    throw new Error('Не удалось связаться с сервером. Проверьте адрес API и подключение к сети.');
  }

  if (!response.ok) {
    let problem;
    try { problem = await response.json(); } catch { /* Ответ может быть без тела. */ }
    const validationMessage = problem?.errors
      ? Object.values(problem.errors).flat()[0]
      : null;
    if (response.status === 401) {
      const error = new Error(problem?.detail || 'Сессия истекла. Войдите снова.');
      error.status = response.status;
      throw error;
    }
    if (response.status === 403) throw new Error(problem?.detail || 'У вас нет доступа к этому действию.');
    if (response.status === 404) {
      const requestMethod = options.method || 'GET';
      const errorMessage = problem?.detail || problem?.title || 'Ресурс не найден.';
      throw new Error(`${errorMessage} Запрос: ${requestMethod} ${path}.`);
    }

    throw new Error(problem?.detail || validationMessage || problem?.message || problem?.title || `Ошибка сервера (${response.status}).`);
  }
  if (response.status === 204) return null;
  if (responseType === 'blob') return response.blob();
  return response.json();
}

export const api = {
  register: registerRequest => request('/api/auth/register', {
    method: 'POST',
    body: JSON.stringify(registerRequest)
  }),
  login: loginRequest => request('/api/auth/login', {
    method: 'POST',
    body: JSON.stringify(loginRequest)
  }),
  me: () => request('/api/auth/me'),
  updateProfile: profile => request('/api/auth/me', {
    method: 'PUT',
    body: JSON.stringify(profile)
  }),
  telegramLinkCode: () => request('/api/auth/telegram/link-code', {
    method: 'POST'
  }),
  telegramUnlink: () => request('/api/auth/telegram', {
    method: 'DELETE'
  }),
  accountDeletionImpact: () => request('/api/auth/me/deletion-impact'),
  deleteAccount: requestBody => request('/api/auth/me', {
    method: 'DELETE',
    body: JSON.stringify(requestBody)
  }),
  notifications: () => request('/api/notifications'),
  unreadNotificationCount: () => request('/api/notifications/unread-count'),
  sendTestEmail: () => request('/api/notifications/test-email', { method: 'POST' }),
  markNotificationRead: notificationId => request(`/api/notifications/${notificationId}/read`, {
    method: 'PUT'
  }),
  groups: () => request('/api/groups'),
  inviteQr: (groupId, url) => request(
    `/api/groups/${groupId}/invite-qr?url=${encodeURIComponent(url)}`,
    { accept: 'image/svg+xml', responseType: 'blob' }
  ),
  createGroup: createGroupRequest => request('/api/groups', {
    method: 'POST',
    body: JSON.stringify(createGroupRequest)
  }),
  updateGroup: (groupId, updateGroupRequest) => request(`/api/groups/${groupId}`, {
    method: 'PUT',
    body: JSON.stringify(updateGroupRequest)
  }),
  deleteGroup: groupId => request(`/api/groups/${groupId}`, { method: 'DELETE' }),
  leaveGroup: groupId => request(`/api/groups/${groupId}/membership`, { method: 'DELETE' }),
  joinGroup: joinGroupRequest => request('/api/groups/join', {
    method: 'POST',
    body: JSON.stringify(joinGroupRequest)
  }),
  group: groupId => request(`/api/groups/${groupId}`),
  draw: groupId => request(`/api/groups/${groupId}/draw`, { method: 'POST' }),
  recipient: groupId => request(`/api/groups/${groupId}/recipient`),
chatConversations: groupId => request(`/api/groups/${groupId}/chat`),
  chatMessages: (groupId, assignmentId) => request(`/api/groups/${groupId}/chat/${assignmentId}/messages`),
  sendChatMessage: (groupId, assignmentId, text) => request(`/api/groups/${groupId}/chat/${assignmentId}/messages`, {
    method: 'POST',
    body: JSON.stringify({ text })
  }),
  getWishlist: groupId => request(`/api/groups/${groupId}/wishlist`),
  wishlist: (groupId, wishlistRequest) => request(`/api/groups/${groupId}/wishlist`, {
    method: 'PUT',
    body: JSON.stringify(wishlistRequest)
  }),
  exclusion: (groupId, exclusionRequest) => request(`/api/groups/${groupId}/exclusions`, {
    method: 'POST',
    body: JSON.stringify(exclusionRequest)
  }),
  removeExclusion: (groupId, exclusionId) => request(`/api/groups/${groupId}/exclusions/${exclusionId}`, { method: 'DELETE' }),
  purchased: groupId => request(`/api/groups/${groupId}/gift-purchased`, { method: 'PUT' }),
  received: groupId => request(`/api/groups/${groupId}/gift-received`, { method: 'PUT' }),
  progress: groupId => request(`/api/groups/${groupId}/progress`),
  reveal: groupId => request(`/api/groups/${groupId}/reveal`),
  setRevealed: (groupId, revealed) => request(`/api/groups/${groupId}/reveal`, {
    method: 'PUT',
    body: JSON.stringify(revealed)
  })
};

export function saveConnection(apiBaseUrl, accessToken) {
  if (apiBaseUrl) localStorage.setItem(API_BASE_KEY, apiBaseUrl.replace(/\/$/, ''));
  else localStorage.removeItem(API_BASE_KEY);
  if (accessToken) localStorage.setItem(ACCESS_TOKEN_KEY, accessToken);
  else localStorage.removeItem(ACCESS_TOKEN_KEY);
}

export function connectionSettings() {
  return {
    baseUrl: localStorage.getItem(API_BASE_KEY) || '',
    token: localStorage.getItem(ACCESS_TOKEN_KEY) || ''
  };
}
