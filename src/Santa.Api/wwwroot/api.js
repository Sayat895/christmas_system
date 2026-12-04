const API_BASE_KEY = 'santa.apiBase';
const TOKEN_KEY = 'santa.authToken';

function apiBase() {
  return (localStorage.getItem(API_BASE_KEY) || window.location.origin).replace(/\/$/, '');
}

export async function request(path, options = {}) {
  const headers = new Headers(options.headers || {});
  headers.set('Accept', 'application/json');
  if (options.body !== undefined) headers.set('Content-Type', 'application/json');
  const token = localStorage.getItem(TOKEN_KEY);
  if (token) headers.set('Authorization', `Bearer ${token}`);

  let response;
  try {
    response = await fetch(`${apiBase()}${path}`, { ...options, headers });
  } catch {
    throw new Error('Не удалось связаться с сервером. Проверьте адрес API и подключение к сети.');
  }

  if (!response.ok) {
    let problem;
    try { problem = await response.json(); } catch { /* Ответ может быть без тела. */ }
    if (response.status === 401) throw new Error('Сервер вернул 401. В проекте ещё не подключён модуль авторизации, поэтому группы откроются после интеграции JWT.');
    if (response.status === 403) throw new Error(problem?.detail || 'У вас нет доступа к этому действию.');
    throw new Error(problem?.detail || problem?.title || `Ошибка сервера (${response.status}).`);
  }
  if (response.status === 204) return null;
  return response.json();
}

export const api = {
  groups: () => request('/api/groups'),
  createGroup: (body) => request('/api/groups', { method: 'POST', body: JSON.stringify(body) }),
  updateGroup: (id, body) => request(`/api/groups/${id}`, { method: 'PUT', body: JSON.stringify(body) }),
  deleteGroup: (id) => request(`/api/groups/${id}`, { method: 'DELETE' }),
  joinGroup: (body) => request('/api/groups/join', { method: 'POST', body: JSON.stringify(body) }),
  group: (id) => request(`/api/groups/${id}`),
  draw: (id) => request(`/api/groups/${id}/draw`, { method: 'POST' }),
  recipient: (id) => request(`/api/groups/${id}/recipient`),
  getWishlist: (id) => request(`/api/groups/${id}/wishlist`),
  wishlist: (id, body) => request(`/api/groups/${id}/wishlist`, { method: 'PUT', body: JSON.stringify(body) }),
  exclusion: (id, body) => request(`/api/groups/${id}/exclusions`, { method: 'POST', body: JSON.stringify(body) }),
  removeExclusion: (id, exclusionId) => request(`/api/groups/${id}/exclusions/${exclusionId}`, { method: 'DELETE' }),
  purchased: (id) => request(`/api/groups/${id}/gift-purchased`, { method: 'PUT' }),
  received: (id) => request(`/api/groups/${id}/gift-received`, { method: 'PUT' }),
  progress: (id) => request(`/api/groups/${id}/progress`),
  reveal: (id) => request(`/api/groups/${id}/reveal`),
  setRevealed: (id, revealed) => request(`/api/groups/${id}/reveal`, { method: 'PUT', body: JSON.stringify(revealed) }),
};

export function saveConnection(baseUrl, token) {
  if (baseUrl) localStorage.setItem(API_BASE_KEY, baseUrl.replace(/\/$/, ''));
  else localStorage.removeItem(API_BASE_KEY);
  if (token) localStorage.setItem(TOKEN_KEY, token);
  else localStorage.removeItem(TOKEN_KEY);
}

export function connectionSettings() {
  return { baseUrl: localStorage.getItem(API_BASE_KEY) || '', token: localStorage.getItem(TOKEN_KEY) || '' };
}
