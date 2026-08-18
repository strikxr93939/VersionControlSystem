// API_BASE берётся из .env (REACT_APP_API_URL).
// Для локальных тестов: http://localhost:5186
// После переезда на сервер: http://10.0.0.X:5186
const API_BASE = process.env.REACT_APP_API_URL || 'http://localhost:5186';

async function request(path, options = {}) {
  const res = await fetch(`${API_BASE}${path}`, {
    headers: { 'Content-Type': 'application/json', ...options.headers },
    ...options,
  });
  if (!res.ok) throw new Error(`API ${res.status}: ${await res.text()}`);
  if (res.status === 204) return null;
  const text = await res.text();
  return text ? JSON.parse(text) : null;
}

// ── Violations ─────────────────────────────────────────────────────────
export const getViolations = (limit = 100) =>
  request(`/api/violations?limit=${limit}`);

export const deleteViolation = (id) =>
  request(`/api/violations/${id}`, { method: 'DELETE' });

// ── Policies ───────────────────────────────────────────────────────────
export const getPolicies = () => request('/api/policies');

export const createPolicy = (body) =>
  request('/api/policies', { method: 'POST', body: JSON.stringify(body) });

export const updatePolicy = (id, body) =>
  request(`/api/policies/${id}/update`, { method: 'POST', body: JSON.stringify(body) });

export const togglePolicy = (id) =>
  request(`/api/policies/${id}/toggle`, { method: 'PATCH' });

export const deletePolicy = (id, reason, deletedBy = 'admin') =>
  request(`/api/policies/${id}/delete`, {
    method: 'POST',
    body: JSON.stringify({ reason, deletedBy }),
  });

// Archive of deleted policies (with reasons).
export const getDeletedPolicies = () => request('/api/policies/deleted');

// ── Computers ──────────────────────────────────────────────────────────
export const getComputers = () => request('/api/computers');

export const createComputer = (body) =>
  request('/api/computers', { method: 'POST', body: JSON.stringify(body) });

export const createComputersBulk = (list) =>
  request('/api/computers/bulk', { method: 'POST', body: JSON.stringify(list) });

export const updateComputer = (id, body) =>
  request(`/api/computers/${id}`, { method: 'PUT', body: JSON.stringify(body) });

export const deleteComputer = (id) =>
  request(`/api/computers/${id}`, { method: 'DELETE' });

// ── Agent tasks (TPO update / check) ───────────────────────────────────
export const getAgentTasks = (limit = 100) =>
  request(`/api/agent-tasks?limit=${limit}`);

export const createAgentTask = (body) =>
  request('/api/agent-tasks', { method: 'POST', body: JSON.stringify(body) });

export const bulkUpdateTpo = (body = {}) =>
  request('/api/agent-tasks/bulk-update-tpo', { method: 'POST', body: JSON.stringify(body) });

export const deleteAgentTask = (id) =>
  request(`/api/agent-tasks/${id}`, { method: 'DELETE' });

