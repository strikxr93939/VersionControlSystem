import React, { useEffect, useState, useCallback, useRef } from 'react';

import { getConnection } from './signalr';
import {
  getViolations, deleteViolation,
  getPolicies, createPolicy, updatePolicy, togglePolicy, deletePolicy, getDeletedPolicies,
  getComputers, createComputer, createComputersBulk, updateComputer, deleteComputer,
  getAgentTasks, createAgentTask, deleteAgentTask, bulkUpdateTpo,
} from './api';


const BLOCK_TYPE_LABELS = ['⚠️ Предупреждение', '🔶 Мягкая блокировка', '🔴 Жёсткая блокировка (kill)', '⏱️ Тайм-аут'];
const BLOCK_TYPE_COLORS = ['#f59e0b', '#f97316', '#ef4444', '#8b5cf6'];

const TASK_STATUS = {
  Pending: { color: '#f59e0b', label: '⏳ В ожидании' },
  Running: { color: '#60a5fa', label: '⚙️ В процессе' },
  Completed: { color: '#22c55e', label: '✅ Завершено' },
  Failed: { color: '#ef4444', label: '❌ Ошибка' },
};

function fmt(dt) {
  if (!dt) return '—';
  return new Date(dt).toLocaleString('ru-RU');
}
function timeAgo(dt) {
  if (!dt) return '—';
  const diff = Date.now() - new Date(dt).getTime();
  const s = Math.floor(diff / 1000);
  if (s < 60) return `${s}с назад`;
  if (s < 3600) return `${Math.floor(s / 60)}м назад`;
  return `${Math.floor(s / 3600)}ч назад`;
}
function toLocalInput(iso) {
  if (!iso) return '';
  return new Date(iso).toISOString().slice(0, 16);
}

function Badge({ type }) {
  const label = BLOCK_TYPE_LABELS[type] ?? '❓ Unknown';
  const color = BLOCK_TYPE_COLORS[type] ?? '#6b7280';
  return (
    <span
      style={{
        background: color + '22',
        color,
        border: `1px solid ${color}`,
        borderRadius: 6,
        padding: '2px 8px',
        fontSize: 12,
        fontWeight: 600,
      }}
    >
      {label}
    </span>
  );
}

function StatusBadge({ status }) {
  const s = TASK_STATUS[status] ?? { color: '#6b7280', label: status };
  return (
    <span
      style={{
        background: s.color + '22',
        color: s.color,
        border: `1px solid ${s.color}`,
        borderRadius: 6,
        padding: '2px 8px',
        fontSize: 12,
        fontWeight: 600,
      }}
    >
      {s.label}
    </span>
  );
}

function StatusDot({ connected }) {
  return (
    <span
      style={{
        display: 'inline-block',
        width: 10,
        height: 10,
        borderRadius: '50%',
        background: connected ? '#22c55e' : '#ef4444',
        boxShadow: connected ? '0 0 6px #22c55e' : '0 0 6px #ef4444',
        marginRight: 6,
      }}
    />
  );
}

function ViolationsPanel({ violations, onDelete }) {
  return (
    <div>
      <div style={{ display: 'flex', justifyContent: 'space-between', marginBottom: 12 }}>
        <h2 style={{ margin: 0, fontSize: 18 }}>
          🚨 Нарушения
          <span
            style={{
              marginLeft: 10,
              background: '#ef444422',
              color: '#ef4444',
              border: '1px solid #ef4444',
              borderRadius: 12,
              padding: '1px 10px',
              fontSize: 13,
            }}
          >
            {violations.length}
          </span>
        </h2>
      </div>

      {violations.length === 0 ? (
        <div style={styles.empty}>✅ Нарушения не обнаружены</div>
      ) : (
        <div style={styles.list}>
          {violations.map((v) => (
            <div key={v.id} style={styles.card}>
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-start' }}>
                <div>
                  <span style={{ fontWeight: 700, fontSize: 15 }}>💻 {v.computerName}</span>
                  <span style={{ margin: '0 8px', color: '#6b7280' }}>›</span>
                  <span style={{ fontWeight: 600, color: '#f97316' }}>⚙️ {v.programName}</span>
                </div>
                <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
                  <Badge type={v.blockType} />
                  <button onClick={() => onDelete(v.id)} style={styles.delBtn} title="Удалить">
                    ✕
                  </button>
                </div>
              </div>

              <div style={{ marginTop: 6, display: 'flex', gap: 16, flexWrap: 'wrap' }}>
                {v.version && (
                  <span style={styles.meta}>
                    Версия: <b>{v.version}</b>
                  </span>
                )}
                {v.requiredVersion && (
                  <span style={styles.meta}>
                    Требуемая версия: <b>{v.requiredVersion}</b>
                  </span>
                )}
                <span style={styles.meta}>
                  Действие: <b>{v.userAction}</b>
                </span>
                {v.userName && (
                  <span style={styles.meta}>
                    Пользователь: <b>{v.userName}</b>
                  </span>
                )}
                <span style={{ ...styles.meta, marginLeft: 'auto', color: '#9ca3af' }}>
                  🕐 {timeAgo(v.timestamp)}
                </span>
              </div>

              {v.message && (
                <div style={{ marginTop: 6, color: '#d97706', fontSize: 13, fontStyle: 'italic' }}>
                  📝 {v.message}
                </div>
              )}
            </div>
          ))}
        </div>
      )}
    </div>
  );
}

function Modal({ title, onClose, children }) {
  return (
    <div style={styles.modalOverlay} onClick={onClose}>
      <div style={styles.modalBox} onClick={(e) => e.stopPropagation()}>
        <div
          style={{
            display: 'flex',
            justifyContent: 'space-between',
            alignItems: 'center',
            marginBottom: 14,
          }}
        >
          <h3 style={{ margin: 0, fontSize: 16 }}>{title}</h3>
          <button onClick={onClose} style={styles.delBtn}>
            ✕
          </button>
        </div>
        {children}
      </div>
    </div>
  );
}

const emptyPolicy = {
  programPattern: '',
  minVersion: '',
  maxVersion: '',
  blockType: 0,
  workshop: '',
  message: '',
  isActive: true,
  startTime: new Date().toISOString().slice(0, 16),
  endTime: '',
  exceptions: '',
};

function PoliciesPanel({ policies, onRefresh }) {
  const [form, setForm] = useState(emptyPolicy);
  const [editingId, setEditingId] = useState(null);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState('');
  const formRef = useRef(null);

  const [deleteTarget, setDeleteTarget] = useState(null);
  const [deleteReason, setDeleteReason] = useState('');
  const [deleteBy, setDeleteBy] = useState('admin');
  const [deleting, setDeleting] = useState(false);
  const [deleteError, setDeleteError] = useState('');

  const [showLog, setShowLog] = useState(false);
  const [deletedLog, setDeletedLog] = useState([]);
  const [logLoading, setLogLoading] = useState(false);

  const set = (k, v) => setForm((f) => ({ ...f, [k]: v }));
  const isEditing = editingId !== null;

  const resetForm = () => {
    setForm(emptyPolicy);
    setEditingId(null);
    setError('');
  };

  const startEdit = (p) => {
    setEditingId(p.id);
    setError('');
    setForm({
      programPattern: p.programPattern || '',
      minVersion: p.minVersion || '',
      maxVersion: p.maxVersion || '',
      blockType: p.blockType ?? 0,
      workshop: p.workshop || '',
      message: p.message || '',
      isActive: p.isActive,
      startTime: toLocalInput(p.startTime),
      endTime: toLocalInput(p.endTime),
      exceptions: p.exceptions || '',
    });
    formRef.current?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  };

  const handleSubmit = async () => {
    if (!form.programPattern.trim()) {
      setError('Требуется шаблон программы');
      return;
    }
    setSaving(true);
    setError('');
    try {
      const payload = {
        ...form,
        blockType: parseInt(form.blockType),
        startTime: form.startTime ? new Date(form.startTime).toISOString() : new Date().toISOString(),
        endTime: form.endTime ? new Date(form.endTime).toISOString() : null,
      };
      if (isEditing) await updatePolicy(editingId, payload);
      else await createPolicy(payload);

      resetForm();
      onRefresh();
    } catch (e) {
      setError(e.message);
    } finally {
      setSaving(false);
    }
  };

  const handleToggle = async (id) => {
    try {
      await togglePolicy(id);
      onRefresh();
    } catch (e) {
      alert(e.message);
    }
  };

  const openDelete = (p) => {
    setDeleteTarget(p);
    setDeleteReason('');
    setDeleteBy('admin');
    setDeleteError('');
  };

  const confirmDelete = async () => {
    if (!deleteReason.trim()) {
      setDeleteError('Укажите причину удаления — без неё удалить нельзя');
      return;
    }
    setDeleting(true);
    setDeleteError('');
    try {
      await deletePolicy(deleteTarget.id, deleteReason.trim(), deleteBy.trim() || 'admin');
      if (editingId === deleteTarget.id) resetForm();
      setDeleteTarget(null);
      onRefresh();
      if (showLog) loadLog();
    } catch (e) {
      setDeleteError(e.message);
    } finally {
      setDeleting(false);
    }
  };

  const loadLog = useCallback(async () => {
    setLogLoading(true);
    try {
      setDeletedLog(await getDeletedPolicies());
    } catch (e) {
      console.error(e);
    } finally {
      setLogLoading(false);
    }
  }, []);

  const toggleLog = () => {
    const next = !showLog;
    setShowLog(next);
    if (next) loadLog();
  };

  return (
    <div>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 16 }}>
        <h2 style={{ margin: 0, fontSize: 18 }}>📋 Ограничения</h2>
        <button style={styles.secondaryBtn} onClick={toggleLog}>
          {showLog ? '← Назад к ограничениям' : '🗄️ Лог удалённых ограничений'}
        </button>
      </div>

      {showLog ? (
        <div>
          <h3 style={{ margin: '0 0 12px', fontSize: 15 }}>🗄️ Удалённые ограничения — архив</h3>
          {logLoading ? (
            <div style={styles.empty}>Loading…</div>
          ) : deletedLog.length === 0 ? (
            <div style={styles.empty}>Пока не было удалённых ограничений.</div>
          ) : (
            <div style={styles.list}>
              {deletedLog.map((d) => (
                <div key={d.id} style={{ ...styles.card, borderLeft: '4px solid #ef4444' }}>
                  <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                    <code style={{ fontWeight: 700, fontSize: 15 }}>🔍 {d.programPattern}</code>
                    <Badge type={d.blockType} />
                  </div>
                  <div style={{ marginTop: 6, display: 'flex', gap: 16, flexWrap: 'wrap' }}>
                    {d.workshop && <span style={styles.meta}>🏭 {d.workshop}</span>}
                    {d.minVersion && (
                      <span style={styles.meta}>
                        Мин: <b>{d.minVersion}</b>
                      </span>
                    )}
                    {d.maxVersion && (
                      <span style={styles.meta}>
                        Макс: <b>{d.maxVersion}</b>
                      </span>
                    )}
                    <span style={styles.meta}>
                      Было: <b>{d.wasActive ? 'Активно' : 'Неактивно'}</b>
                    </span>
                  </div>

                  <div
                    style={{
                      marginTop: 8,
                      padding: '8px 10px',
                      background: '#ef444411',
                      border: '1px solid #ef444433',
                      borderRadius: 6,
                    }}
                  >
                    <div style={{ fontSize: 13, color: '#fca5a5', fontWeight: 600 }}>🗑️ Причина: {d.reason}</div>
                    <div style={{ marginTop: 4, fontSize: 12, color: '#9ca3af' }}>
                      Удалил(а) <b>{d.deletedBy}</b> · {fmt(d.deletedAt)}
                    </div>
                  </div>
                </div>
              ))}
            </div>
          )}
        </div>
      ) : (
        <>
          <div
            ref={formRef}
            style={{
              ...styles.formBox,
              borderColor: isEditing ? '#60a5fa' : '#334155',
            }}
          >
            <h3 style={{ margin: '0 0 12px', fontSize: 15 }}>{isEditing ? '✏️ Редактировать ограничение' : '➕ Новое ограничение'}</h3>

            <div style={styles.formGrid}>
              <label style={styles.label}>
                Шаблон программы *
                <input
                  style={styles.input}
                  value={form.programPattern}
                  onChange={(e) => set('programPattern', e.target.value)}
                  placeholder="chrome, teams, notepad…"
                />
              </label>

              <label style={styles.label}>
                Тип блокировки
                <select style={styles.input} value={form.blockType} onChange={(e) => set('blockType', e.target.value)}>
                  <option value={0}>⚠️ Предупреждение</option>
                  <option value={1}>🔶 Мягкая блокировка</option>
                  <option value={2}>🔴 Жёсткая блокировка (kill)</option>
                  <option value={3}>⏱️ Тайм-аут</option>
                </select>
              </label>

              <label style={styles.label}>
                Мин. версия
                <input style={styles.input} value={form.minVersion} onChange={(e) => set('minVersion', e.target.value)} placeholder="1.0.0.0" />
              </label>

              <label style={styles.label}>
                Макс. версия
                <input style={styles.input} value={form.maxVersion} onChange={(e) => set('maxVersion', e.target.value)} placeholder="optional" />
              </label>

              <label style={styles.label}>
                Workshop
                <input style={styles.input} value={form.workshop} onChange={(e) => set('workshop', e.target.value)} placeholder="Workshop A" />
              </label>

              <label style={styles.label}>
                Исключения (компьютеры)
                <input style={styles.input} value={form.exceptions} onChange={(e) => set('exceptions', e.target.value)} placeholder="PC-001, PC-002" />
              </label>

              <label style={styles.label}>
                Время начала
                <input
                  type="datetime-local"
                  style={styles.input}
                  value={form.startTime}
                  onChange={(e) => set('startTime', e.target.value)}
                />
              </label>

              <label style={styles.label}>
                Время окончания (опционально)
                <input type="datetime-local" style={styles.input} value={form.endTime} onChange={(e) => set('endTime', e.target.value)} />
              </label>

              <label style={{ ...styles.label, gridColumn: '1 / -1' }}>
                Сообщение
                <input
                  style={styles.input}
                  value={form.message}
                  onChange={(e) => set('message', e.target.value)}
                  placeholder="Human-readable policy message"
                />
              </label>
            </div>

            <div style={{ display: 'flex', alignItems: 'center', gap: 12, marginTop: 12 }}>
              <label style={{ display: 'flex', alignItems: 'center', gap: 6, cursor: 'pointer' }}>
                <input type="checkbox" checked={form.isActive} onChange={(e) => set('isActive', e.target.checked)} />
                Активно
              </label>
              {error && <span style={{ color: '#ef4444', fontSize: 13 }}>❌ {error}</span>}
              <div style={{ marginLeft: 'auto', display: 'flex', gap: 8 }}>
                {isEditing && (
                  <button style={styles.secondaryBtn} onClick={resetForm} disabled={saving}>
                    Отмена
                  </button>
                )}
                <button style={styles.btn} onClick={handleSubmit} disabled={saving}>
                  {saving ? '⏳ Сохранение…' : isEditing ? '💾 Сохранить изменения' : '✅ Создать ограничение'}
                </button>
              </div>
            </div>
          </div>

          {policies.length === 0 ? <div style={styles.empty}>Пока нет созданных ограничений.</div> : null}
        </>
      )}

      {!showLog && policies.length > 0 && (
        <div style={styles.list}>
          {policies.map((p) => (
            <div
              key={p.id}
              style={{
                ...styles.card,
                borderLeft: `4px solid ${p.isActive ? '#22c55e' : '#6b7280'}`,
                outline: editingId === p.id ? '1px solid #60a5fa' : 'none',
              }}
            >
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                <div>
                  <div style={{ display: 'flex', flexWrap: 'wrap', gap: 10, alignItems: 'center' }}>
                    <code style={{ fontWeight: 700, fontSize: 15 }}>🔍 {p.programPattern}</code>
                    {p.minVersion && (
                      <span style={{ color: '#6b7280', fontSize: 13, fontWeight: 600 }}>
                        Мин: <span style={{ color: '#94a3b8', fontWeight: 800 }}>{p.minVersion}</span>
                      </span>
                    )}
                  </div>
                  {p.workshop && (
                    <span style={{ marginLeft: 10, color: '#6b7280', fontSize: 13 }}>
                      🏭 {p.workshop}
                    </span>
                  )}
                </div>
                <div style={{ display: 'flex', gap: 8 }}>
                  <Badge type={p.blockType} />
                  <button onClick={() => startEdit(p)} style={styles.editBtn}>
                    ✏️ Edit
                  </button>
                  <button
                    onClick={() => handleToggle(p.id)}
                    style={{
                      ...styles.btn,
                      background: p.isActive ? '#22c55e22' : '#6b728022',
                      color: p.isActive ? '#22c55e' : '#9ca3af',
                      border: `1px solid ${p.isActive ? '#22c55e' : '#6b7280'}`,
                      padding: '3px 10px',
                    }}
                  >
                    {p.isActive ? '🟢 Active' : '⚫ Inactive'}
                  </button>
                  <button onClick={() => openDelete(p)} style={styles.delBtn}>
                    ✕
                  </button>
                </div>
              </div>
            </div>
          ))}
        </div>
      )}

      {deleteTarget && (
        <Modal title={`Удалить политику «${deleteTarget.programPattern}»`} onClose={() => setDeleteTarget(null)}>
          <div style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
            <label style={styles.label}>
              Причина удаления *
              <input
                style={styles.input}
                placeholder="Например, устаревшая версия, дубликат…"
                value={deleteReason}
                onChange={(e) => setDeleteReason(e.target.value)}
              />
            </label>
            <label style={styles.label}>
              Кто удаляет
              <input style={styles.input} value={deleteBy} onChange={(e) => setDeleteBy(e.target.value)} />
            </label>
            {deleteError && <div style={{ color: '#ef4444', fontSize: 13 }}>❌ {deleteError}</div>}
            <div style={{ display: 'flex', justifyContent: 'flex-end', gap: 8 }}>
              <button style={styles.secondaryBtn} onClick={() => setDeleteTarget(null)} disabled={deleting}>
                Отмена
              </button>
              <button style={{ ...styles.btn, background: '#ef4444' }} onClick={confirmDelete} disabled={deleting}>
                {deleting ? '⏳ Удаление…' : '🗑️ Удалить'}
              </button>
            </div>
          </div>
        </Modal>
      )}
    </div>
  );
}

const emptyComputer = {
  name: '',
  workshop: '',
  ipAddress: '',
  osVersion: '',
  lastUser: '',
  isOnline: false,
};

function ComputersPanel({ computers, onRefresh, onRunTask, onBulkUpdateTpo, onBulkUpdateTpoByWorkshop }) {
  const [form, setForm] = useState(emptyComputer);

  const [editingId, setEditingId] = useState(null);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState('');
  const [bulkText, setBulkText] = useState('');
  const [bulkOpen, setBulkOpen] = useState(false);
  const formRef = useRef(null);

  const set = (k, v) => setForm((f) => ({ ...f, [k]: v }));
  const isEditing = editingId !== null;

  const resetForm = () => {
    setForm(emptyComputer);
    setEditingId(null);
    setError('');
  };

  const startEdit = (c) => {
    setEditingId(c.id);
    setError('');
    setForm({
      name: c.name || '',
      workshop: c.workshop || '',
      ipAddress: c.ipAddress || '',
      osVersion: c.osVersion || '',
      lastUser: c.lastUser || '',
      isOnline: c.isOnline,
    });
    formRef.current?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  };

  const handleSubmit = async () => {
    if (!form.name.trim()) {
      setError('Требуется имя компьютера');
      return;
    }
    setSaving(true);
    setError('');
    try {
      if (isEditing) await updateComputer(editingId, form);
      else await createComputer(form);
      resetForm();
      onRefresh();
    } catch (e) {
      setError(e.message);
    } finally {
      setSaving(false);
    }
  };

  const handleDelete = async (c) => {
    if (!window.confirm(`Delete computer "${c.name}"?`)) return;
    try {
      await deleteComputer(c.id);
      if (editingId === c.id) resetForm();
      onRefresh();
    } catch (e) {
      alert(e.message);
    }
  };

  const handleBulkAdd = async () => {
    const list = bulkText
      .split('\n')
      .map((l) => l.trim())
      .filter(Boolean)
      .map((line) => {
        const [name, workshop = '', ipAddress = ''] = line.split(';').map((s) => s.trim());
        return { name, workshop, ipAddress, osVersion: '', lastUser: '', isOnline: false };
      })
      .filter((c) => c.name);

    if (list.length === 0) {
      setError('Вставьте хотя бы одно имя компьютера');
      return;
    }

    setSaving(true);
    setError('');
    try {
      const res = await createComputersBulk(list);
      setBulkText('');
      setBulkOpen(false);
      onRefresh();
      const created = res?.created?.length ?? 0;
      const skipped = res?.skipped?.length ?? 0;
      alert(`Added ${created} computer(s).` + (skipped ? ` Skipped ${skipped} (already exist or empty).` : ''));
    } catch (e) {
      setError(e.message);
    } finally {
      setSaving(false);
    }
  };

  return (
    <div>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 16, gap: 12, flexWrap: 'wrap' }}>
        <h2 style={{ margin: 0, fontSize: 18 }}>🖥️ Компьютеры ({computers.length})</h2>
        <div style={{ display: 'flex', gap: 10, alignItems: 'center', flexWrap: 'wrap' }}>
          <button
            style={styles.secondaryBtn}
            onClick={onBulkUpdateTpo}
            disabled={computers.length === 0}
            title="Поставить UpdateTPO всем компьютерам из БД"
          >
            🧰 UpdateTPO всем
          </button>
          <button style={styles.secondaryBtn} onClick={() => setBulkOpen((o) => !o)}>
            {bulkOpen ? '✕ Закрыть массовое добавление' : '📋 Массовое добавление'}
          </button>
        </div>
      </div>

      {/* Сетка по цехам должна быть выше добавления компьютеров */}
      {(() => {
        const wsGroups = ['5', '7', '19', '25'];
        const byWs = new Map();
        for (const ws of wsGroups) byWs.set(ws, []);
        const others = [];


        for (const c of computers) {
          const ws = (c.workshop ?? '').toString().trim();
          if (byWs.has(ws)) byWs.get(ws).push(c);
          else others.push(c);
        }

        const renderGroup = (ws) => {
          const list = byWs.get(ws) ?? [];
          return (
            <div key={ws} style={{ ...styles.card, borderLeft: '4px solid #60a5fa', padding: 12, marginBottom: 10 }}>
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 10 }}>
                <div>
                  <div style={{ fontWeight: 800, fontSize: 15 }}>🏭 Цех {ws}</div>
                  <div style={{ fontSize: 12, color: '#94a3b8' }}>
                    🟢 {list.filter((c) => c.isOnline).length} в сети / {list.length} всего
                  </div>
                </div>
                <button
                  style={{ ...styles.btn, padding: '7px 14px', background: '#60a5fa' }}
                  onClick={() => onBulkUpdateTpoByWorkshop(ws)}
                  disabled={list.length === 0}
                  title={`Queue UpdateTPO только для workshop=${ws}`}
                >
                  🔄 UpdateTPO по цеху
                </button>
              </div>
            </div>
          );
        };

        return (
          <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 12, marginBottom: 16 }}>
            {wsGroups.map((ws) => renderGroup(ws))}
            <div style={{ ...styles.card, padding: 12, marginBottom: 10, borderLeft: '4px solid #334155' }}>
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 10 }}>
                <div>
                  <div style={{ fontWeight: 800, fontSize: 15 }}>📦 Прочие</div>
                  <div style={{ fontSize: 12, color: '#94a3b8' }}>
                    🟢 {others.filter((c) => c.isOnline).length} в сети / {others.length} всего
                  </div>
                </div>
                <button
                  style={{ ...styles.btn, padding: '7px 14px', background: '#334155' }}
                  disabled
                  title="Массовое обновление для компьютеров без цеха не поддерживается"
                >
                  🔄 UpdateTPO
                </button>
              </div>
            </div>
          </div>
        );
      })()}


      {bulkOpen && (
        <div style={styles.formBox}>
          <h3 style={{ margin: '0 0 8px', fontSize: 15 }}>📋 Массовое добавление компьютеров</h3>
          <p style={{ margin: '0 0 8px', fontSize: 12, color: '#9ca3af' }}>
            One computer per line. Optional: <code>Name; Workshop; IP</code>
          </p>
          <textarea
            style={styles.textarea}
            rows={6}
            value={bulkText}
            onChange={(e) => setBulkText(e.target.value)}
            placeholder={'PC-001\nPC-002; Workshop A; 10.0.0.5\nPC-003; Workshop B'}
          />
          <div style={{ display: 'flex', alignItems: 'center', gap: 12, marginTop: 10 }}>
            {error && <span style={{ color: '#ef4444', fontSize: 13 }}>❌ {error}</span>}
            <button style={{ ...styles.btn, marginLeft: 'auto' }} onClick={handleBulkAdd} disabled={saving}>
              {saving ? '⏳ Добавление…' : '➕ Добавить все'}
            </button>
          </div>
        </div>
      )}

      <div
        ref={formRef}
        style={{
          ...styles.formBox,
          borderColor: isEditing ? '#60a5fa' : '#334155',
        }}
      >
        <h3 style={{ margin: '0 0 12px', fontSize: 15 }}>{isEditing ? '✏️ Редактировать компьютер' : '➕ Добавить компьютер'}</h3>

        <div style={styles.formGrid}>
          <label style={styles.label}>
            Имя *
            <input style={styles.input} value={form.name} onChange={(e) => set('name', e.target.value)} placeholder="PC-001 (must match the machine hostname)" />
          </label>
          <label style={styles.label}>
            Цех
            <input style={styles.input} value={form.workshop} onChange={(e) => set('workshop', e.target.value)} placeholder="Workshop A" />
          </label>
          <label style={styles.label}>
            IP-адрес
            <input style={styles.input} value={form.ipAddress} onChange={(e) => set('ipAddress', e.target.value)} placeholder="10.0.0.5" />
          </label>
          <label style={styles.label}>
            Версия ОС
            <input style={styles.input} value={form.osVersion} onChange={(e) => set('osVersion', e.target.value)} placeholder="Windows 10 22H2" />
          </label>
          <label style={styles.label}>
            Последний пользователь
            <input style={styles.input} value={form.lastUser} onChange={(e) => set('lastUser', e.target.value)} placeholder="ivanov" />
          </label>
        </div>

        <div style={{ display: 'flex', alignItems: 'center', gap: 12, marginTop: 12 }}>
          <label style={{ display: 'flex', alignItems: 'center', gap: 6, cursor: 'pointer' }}>
            <input type="checkbox" checked={form.isOnline} onChange={(e) => set('isOnline', e.target.checked)} />
            В сети
          </label>
          {error && !bulkOpen && <span style={{ color: '#ef4444', fontSize: 13 }}>❌ {error}</span>}
          <div style={{ marginLeft: 'auto', display: 'flex', gap: 8 }}>
            {isEditing && (
              <button style={styles.secondaryBtn} onClick={resetForm} disabled={saving}>
                Отмена
              </button>
            )}
            <button style={styles.btn} onClick={handleSubmit} disabled={saving}>
              {saving ? '⏳ Сохранение…' : isEditing ? '💾 Сохранить изменения' : '✅ Добавить компьютер'}
            </button>
          </div>
        </div>
      </div>

      {computers.length === 0 ? (
        <div style={styles.empty}>Компьютеры не зарегистрированы.</div>
      ) : (
        <div style={styles.list}>
          {computers.map((c) => (
            <div key={c.id} style={{ ...styles.card, borderLeft: `4px solid ${c.isOnline ? '#22c55e' : '#ef4444'}` }}>
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                <span style={{ fontWeight: 700 }}>
                  {c.isOnline ? '🟢' : '🔴'} {c.name}
                </span>
                <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
                  <span style={{ color: '#9ca3af', fontSize: 13 }}>Последний раз: {timeAgo(c.lastSeen)}</span>
                  <button onClick={() => startEdit(c)} style={styles.editBtn}>
                    ✏️ Edit
                  </button>
                  <button onClick={() => handleDelete(c)} style={styles.delBtn}>
                    ✕
                  </button>
                </div>
              </div>

              <div style={{ marginTop: 6, display: 'flex', gap: 16, flexWrap: 'wrap' }}>
                {c.workshop && <span style={styles.meta}>🏭 {c.workshop}</span>}
                {c.ipAddress && <span style={styles.meta}>🌐 {c.ipAddress}</span>}
                {c.lastUser && <span style={styles.meta}>👤 {c.lastUser}</span>}
                {c.osVersion && <span style={styles.meta}>💿 {c.osVersion}</span>}
              </div>

              <div style={{ marginTop: 10, paddingTop: 10, borderTop: '1px dashed #334155', display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap' }}>
                <span style={{ ...styles.meta, fontWeight: 600 }}>ТПО:</span>
                <button
                  style={{ ...styles.taskBtn, borderColor: '#60a5fa', color: '#60a5fa' }}
                  onClick={() => onRunTask(c.name, 'UpdateTPO')}
                  title="UpdateTPO обновляет и действующие, и тестовые ТПО + ярлыки"
                >
                  🔄 Обновить ТПО
                </button>
              </div>
            </div>
          ))}
        </div>
      )}
    </div>
  );
}

function WorkshopPanel({ workshop, computers, onRunTask, onBulkUpdateTpoByWorkshop }) {
  const list = computers.filter((c) => (c.workshop ?? '').toString().trim() === workshop);
  const online = list.filter((c) => c.isOnline).length;

  return (
    <div>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 16, gap: 12, flexWrap: 'wrap' }}>
        <h2 style={{ margin: 0, fontSize: 18 }}>🏭 Цех {workshop}</h2>
        <div style={{ display: 'flex', gap: 10, alignItems: 'center', flexWrap: 'wrap' }}>
          <span style={styles.meta}>
            🟢 В сети: <b>{online}</b> из <b>{list.length}</b>
          </span>
          <button
            style={{ ...styles.btn, padding: '7px 14px', background: '#60a5fa' }}
            onClick={() => onBulkUpdateTpoByWorkshop(workshop)}
            disabled={list.length === 0}
          >
            🔄 Обновить ТПО во всём цехе
          </button>
        </div>
      </div>

      {list.length === 0 ? (
        <div style={styles.empty}>В этом цехе нет компьютеров.</div>
      ) : (
        <div style={styles.list}>
          {list.map((c) => (
            <div key={c.id} style={{ ...styles.card, borderLeft: `4px solid ${c.isOnline ? '#22c55e' : '#ef4444'}` }}>
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                <span style={{ fontWeight: 700 }}>
                  {c.isOnline ? '🟢' : '🔴'} {c.name}
                </span>
                <span style={{ color: '#9ca3af', fontSize: 13 }}>Последний раз: {timeAgo(c.lastSeen)}</span>
              </div>

              <div style={{ marginTop: 6, display: 'flex', gap: 16, flexWrap: 'wrap' }}>
                {c.ipAddress && <span style={styles.meta}>🌐 {c.ipAddress}</span>}
                {c.lastUser && <span style={styles.meta}>👤 {c.lastUser}</span>}
                {c.osVersion && <span style={styles.meta}>💿 {c.osVersion}</span>}
              </div>

              <div style={{ marginTop: 10, paddingTop: 10, borderTop: '1px dashed #334155', display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap' }}>
                <button
                  style={{ ...styles.taskBtn, borderColor: '#60a5fa', color: '#60a5fa' }}
                  onClick={() => onRunTask(c.name, 'UpdateTPO')}
                >
                  🔄 Обновить ТПО
                </button>
              </div>
            </div>
          ))}
        </div>
      )}
    </div>
  );
}

function TasksPanel({ tasks, onDelete }) {
  const [openId, setOpenId] = useState(null);

  const typeLabel = (t) => (t === 'UpdateTPO' ? '🔄 Update TPO' : t === 'CheckTPO' ? '🔍 Check TPO' : t);

  return (
    <div>
      <h2 style={{ margin: '0 0 16px', fontSize: 18 }}>🧰 Задачи ТПО ({tasks.length})</h2>

      {tasks.length === 0 ? (
        <div style={styles.empty}>Пока нет задач. Запустите задачу на вкладке «Компьютеры».</div>
      ) : (
        <div style={styles.list}>
          {tasks.map((t) => {
            const color = (TASK_STATUS[t.status] ?? {}).color ?? '#6b7280';
            return (
              <div key={t.id} style={{ ...styles.card, borderLeft: `4px solid ${color}` }}>
                <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                  <div>
                    <span style={{ fontWeight: 700, fontSize: 15 }}>💻 {t.computerName}</span>
                    <span style={{ margin: '0 8px', color: '#6b7280' }}>›</span>
                    <span style={{ fontWeight: 600 }}>{typeLabel(t.taskType)}</span>
                  </div>
                  <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
                    <StatusBadge status={t.status} />
                    <button onClick={() => onDelete(t.id)} style={styles.delBtn}>
                      ✕
                    </button>
                  </div>
                </div>

                <div style={{ marginTop: 6, display: 'flex', gap: 16, flexWrap: 'wrap' }}>
                  <span style={styles.meta}>Created: {fmt(t.createdAt)}</span>
                  {t.startedAt && <span style={styles.meta}>Started: {fmt(t.startedAt)}</span>}
                  {t.completedAt && <span style={styles.meta}>Finished: {fmt(t.completedAt)}</span>}
                  {(t.status === 'Completed' || t.status === 'Failed') && (
                    <span style={styles.meta}>
                      Exit code: <b>{t.exitCode}</b>
                    </span>
                  )}
                  {t.createdBy && <span style={styles.meta}>By: {t.createdBy}</span>}
                </div>

                {t.output && (
                  <div style={{ marginTop: 8 }}>
                    <button style={styles.secondaryBtn} onClick={() => setOpenId(openId === t.id ? null : t.id)}>
                      {openId === t.id ? '▲ Hide output' : '▼ Show output'}
                    </button>
                    {openId === t.id && <pre style={styles.outputBox}>{t.output}</pre>}
                  </div>
                )}
              </div>
            );
          })}
        </div>
      )}
    </div>
  );
}

export default function App() {
  const [tab, setTab] = useState('violations');

  const [violations, setViolations] = useState([]);
  const [policies, setPolicies] = useState([]);
  const [computers, setComputers] = useState([]);
  const [tasks, setTasks] = useState([]);
  const [connected, setConnected] = useState(false);
  const [toasts, setToasts] = useState([]);
  const connRef = useRef(null);

  const toast = useCallback((msg, color = '#22c55e') => {
    const id = Date.now() + Math.random();
    setToasts((t) => [...t, { id, msg, color }]);
    setTimeout(() => setToasts((t) => t.filter((x) => x.id !== id)), 4000);
  }, []);

  const loadViolations = useCallback(async () => {
    try {
      setViolations(await getViolations(100));
    } catch (e) {
      console.error(e);
    }
  }, []);

  const loadPolicies = useCallback(async () => {
    try {
      setPolicies(await getPolicies());
    } catch (e) {
      console.error(e);
    }
  }, []);

  const loadComputers = useCallback(async () => {
    try {
      setComputers(await getComputers());
    } catch (e) {
      console.error(e);
    }
  }, []);

  const loadTasks = useCallback(async () => {
    try {
      setTasks(await getAgentTasks(100));
    } catch (e) {
      console.error(e);
    }
  }, []);

  const loadAll = useCallback(() => {
    loadViolations();
    loadPolicies();
    loadComputers();
    loadTasks();
  }, [loadViolations, loadPolicies, loadComputers, loadTasks]);

  useEffect(() => {
    loadAll();
  }, [loadAll]);

  useEffect(() => {
    const id = setInterval(loadAll, 30_000);
    return () => clearInterval(id);
  }, [loadAll]);

  const loadAllRef = useRef(loadAll);
  const loadPoliciesRef = useRef(loadPolicies);
  const loadComputersRef = useRef(loadComputers);
  const loadTasksRef = useRef(loadTasks);
  const toastRef = useRef(toast);

  useEffect(() => {
    loadAllRef.current = loadAll;
  }, [loadAll]);
  useEffect(() => {
    loadPoliciesRef.current = loadPolicies;
  }, [loadPolicies]);
  useEffect(() => {
    loadComputersRef.current = loadComputers;
  }, [loadComputers]);
  useEffect(() => {
    loadTasksRef.current = loadTasks;
  }, [loadTasks]);
  useEffect(() => {
    toastRef.current = toast;
  }, [toast]);

  useEffect(() => {
    const conn = getConnection();
    connRef.current = conn;

    conn.on('ViolationReceived', (v) => {
      const timestampRaw = v?.timestamp ?? v?.Timestamp;
      const safeTimestamp = timestampRaw ?? new Date().toISOString();

      const normalized = {
        id:
          v?.id ??
          v?.Id ??
          v?.policyId ??
          v?.PolicyId ??
          `${v?.computerName ?? v?.ComputerName ?? 'Unknown'}|${v?.programName ?? v?.ProgramName ?? 'Unknown'}|${safeTimestamp}`,
        computerName: v?.computerName ?? v?.ComputerName ?? 'Unknown',
        programName: v?.programName ?? v?.ProgramName ?? 'Unknown',
        version: v?.version ?? v?.Version ?? '',
        requiredVersion: v?.requiredVersion ?? v?.RequiredVersion ?? '',
        userAction: v?.userAction ?? v?.UserAction ?? '',
        userName: v?.userName ?? v?.UserName ?? '',
        message: v?.message ?? v?.Message ?? '',
        policyPattern: v?.policyPattern ?? v?.PolicyPattern ?? '',
        policyId: v?.policyId ?? v?.PolicyId ?? null,
        blockType: v?.blockType ?? v?.BlockType ?? 0,
        timestamp: safeTimestamp,
      };

      setViolations((prev) => {
        const next = [normalized, ...prev];
        const seen = new Set();
        return next.filter((x) => {
          const k = x?.id;
          if (seen.has(k)) return false;
          seen.add(k);
          return true;
        }).slice(0, 100);
      });

      toastRef.current(`🚨 Violation: ${normalized.programName} on ${normalized.computerName}`, '#ef4444');
      loadViolations();
    });

    conn.on('PoliciesUpdated', () => {
      loadPoliciesRef.current();
      toastRef.current('📋 Policies updated');
    });

    conn.on('ComputerStatusChanged', (computer) => {
      loadComputersRef.current();
      if (computer && computer.isOnline === false) {
        const name = computer.name || computer.computerName || 'Unknown';
        const when = computer.lastSeen ? ` (${new Date(computer.lastSeen).toLocaleString('ru-RU')})` : '';
        toastRef.current(`🔴 Offline: ${name}${when}`, '#ef4444');
      }
    });

    conn.on('AgentTaskUpdated', (t) => {
      loadTasksRef.current();
      if (t && t.status) {
        if (t.status === 'Completed') toastRef.current(`✅ ${t.taskType} finished on ${t.computerName}`, '#22c55e');
        else if (t.status === 'Failed') toastRef.current(`❌ ${t.taskType} failed on ${t.computerName}`, '#ef4444');
        else if (t.status === 'Running') toastRef.current(`⚙️ ${t.taskType} running on ${t.computerName}`, '#60a5fa');
      }
    });

    conn.onclose(() => setConnected(false));
    conn.onreconnecting(() => setConnected(false));
    conn.onreconnected(() => {
      setConnected(true);
      loadAllRef.current();
    });

    let stopped = false;
    const start = async () => {
      if (stopped) return;
      try {
        await conn.start();
        setConnected(true);
        toastRef.current('🔗 SignalR connected');
      } catch (e) {
        setConnected(false);
        if (!stopped) setTimeout(start, 5000);
      }
    };

    start();

    return () => {
      stopped = true;
      conn.stop();
    };
  }, [loadViolations]);

  const handleDeleteViolation = async (id) => {
    try {
      await deleteViolation(id);
      setViolations((v) => v.filter((x) => x.id !== id));
      toast('🗑️ Violation deleted');
    } catch (e) {
      alert(e.message);
    }
  };

  const onBulkUpdateTpo = async () => {
    if (!window.confirm('Запустить обновление ТПО ВО ВСЕХ компьютерах из списка?')) return;
    try {
      await bulkUpdateTpo({});
      toast('🧰 Bulk UpdateTPO queued for all computers');
      loadTasks();
      setTab('tasks');
    } catch (e) {
      alert(e.message);
    }
  };

  const onBulkUpdateTpoByWorkshop = async (workshop) => {
    const ws = workshop ?? '';
    if (!ws.trim()) return;
    if (!window.confirm(`Запустить обновление ТПО для цеха ${ws} (по workshop) ?`)) return;
    try {
      await bulkUpdateTpo({ workshop: String(ws) });
      toast(`🧰 Bulk UpdateTPO queued for workshop ${ws}`);
      loadTasks();
      setTab('tasks');
    } catch (e) {
      alert(e.message);
    }
  };

  const handleRunTask = async (computerName, taskType) => {
    const label = taskType === 'UpdateTPO' ? 'обновление ТПО' : 'проверку ТПО';
    if (!window.confirm(`Запустить ${label} на «${computerName}»?`)) return;
    try {
      await createAgentTask({ computerName, taskType, createdBy: 'admin' });
      toast(`🧰 Task queued: ${taskType} → ${computerName}`);
      loadTasks();
      setTab('tasks');
    } catch (e) {
      alert(e.message);
    }
  };

  const handleDeleteTask = async (id) => {
    try {
      await deleteAgentTask(id);
      setTasks((t) => t.filter((x) => x.id !== id));
      toast('🗑️ Task deleted');
    } catch (e) {
      alert(e.message);
    }
  };

  const activeViolations = violations.filter((v) => {
    const age = Date.now() - new Date(v.timestamp).getTime();
    return age < 3600_000;
  });
  const runningTasks = tasks.filter((t) => t.status === 'Pending' || t.status === 'Running');
  const activePolicies = policies.filter((p) => p.isActive).length;

  const workshopTabs = [...new Set(
    computers
      .map((c) => (c.workshop ?? '').toString().trim())
      .filter(Boolean)
  )].sort((a, b) => {
    const na = Number(a);
    const nb = Number(b);
    if (!Number.isNaN(na) && !Number.isNaN(nb)) return na - nb;
    if (!Number.isNaN(na)) return -1;
    if (!Number.isNaN(nb)) return 1;
    return a.localeCompare(b);
  });

  const navItems = [
    ['violations', `🚨 Нарушения (${violations.length})`],
    ['policies', `📋 Ограничения (${policies.length})`],
    ['computers', `🖥️ Компьютеры (${computers.length})`],
    ...workshopTabs.map((ws) => {
      const list = computers.filter((c) => (c.workshop ?? '').toString().trim() === ws);
      const online = list.filter((c) => c.isOnline).length;
      return [`workshop:${ws}`, `🏭 Цех ${ws} (${online}/${list.length})`];
    }),
    ['tasks', `🧰 Задачи ТПО (${tasks.length})`],
  ];

  return (
    <div style={styles.root}>
      <div style={styles.toastContainer}>
        {toasts.map((t) => (
          <div key={t.id} style={{ ...styles.toast, borderLeft: `4px solid ${t.color}` }}>
            {t.msg}
          </div>
        ))}
      </div>

      <header style={styles.header}>
        <div style={{ display: 'flex', alignItems: 'center', gap: 12 }}>
          <span style={{ fontSize: 24 }}>🛡️</span>
          <div>
            <div style={{ fontWeight: 800, fontSize: 18 }}>Панель админа</div>
            <div style={{ fontSize: 12, color: '#9ca3af' }}>Дашборд мониторинга</div>
          </div>
        </div>
        <div style={{ display: 'flex', alignItems: 'center', gap: 24 }}>
          <div style={styles.statBox}>
            <div style={{ fontSize: 20, fontWeight: 700, color: '#ef4444' }}>{activeViolations.length}</div>
            <div style={{ fontSize: 11, color: '#9ca3af' }}>Нарушений</div>
          </div>
          <div style={styles.statBox}>
            <div style={{ fontSize: 20, fontWeight: 700, color: '#22c55e' }}>{activePolicies}</div>
            <div style={{ fontSize: 11, color: '#9ca3af' }}>Активные правила</div>
          </div>
          <div style={styles.statBox}>
            <div style={{ fontSize: 20, fontWeight: 700, color: '#60a5fa' }}>{computers.length}</div>
            <div style={{ fontSize: 11, color: '#9ca3af' }}>компьютеров</div>
          </div>
          <div style={styles.statBox}>
            <div style={{ fontSize: 20, fontWeight: 700, color: '#a78bfa' }}>{runningTasks.length}</div>
            <div style={{ fontSize: 11, color: '#9ca3af' }}>задач в работе</div>
          </div>
          <div style={{ display: 'flex', alignItems: 'center', fontSize: 13 }}>
            <StatusDot connected={connected} />
            {connected ? 'В сети' : 'Оффлайн'}
          </div>
          <button onClick={loadAll} style={styles.refreshBtn}>
            🔄 Refresh
          </button>
        </div>
      </header>

      <nav style={styles.nav}>
        {navItems.map(([key, label]) => (
          <button
            key={key}
            onClick={() => setTab(key)}
            style={{ ...styles.tabBtn, ...(tab === key ? styles.tabActive : {}) }}
          >
            {label}
          </button>
        ))}
      </nav>

      <main style={styles.main}>
        {tab === 'violations' && <ViolationsPanel violations={violations} onDelete={handleDeleteViolation} />}
        {tab === 'policies' && <PoliciesPanel policies={policies} onRefresh={loadPolicies} />}
        {tab === 'computers' && (
          <ComputersPanel
            computers={computers}
            onRefresh={loadComputers}
            onRunTask={handleRunTask}
            onBulkUpdateTpo={onBulkUpdateTpo}
            onBulkUpdateTpoByWorkshop={onBulkUpdateTpoByWorkshop}
          />
        )}
        {tab.startsWith('workshop:') && (
          <WorkshopPanel
            workshop={tab.slice('workshop:'.length)}
            computers={computers}
            onRunTask={handleRunTask}
            onBulkUpdateTpoByWorkshop={onBulkUpdateTpoByWorkshop}
          />
        )}
        {tab === 'tasks' && <TasksPanel tasks={tasks} onDelete={handleDeleteTask} />}
      </main>

    </div>
  );
}

const styles = {
  root: { 

    minHeight: '100vh',
    background: '#0f172a',
    color: '#e2e8f0',
    fontFamily: "'Segoe UI', system-ui, sans-serif",
  },
  header: {
    background: '#1e293b',
    borderBottom: '1px solid #334155',
    padding: '14px 24px',
    display: 'flex',
    justifyContent: 'space-between',
    alignItems: 'center',
  },
  nav: {
    background: '#1e293b',
    borderBottom: '1px solid #334155',
    padding: '0 24px',
    display: 'flex',
    gap: 4,
  },
  tabBtn: {
    background: 'transparent',
    border: 'none',
    color: '#94a3b8',
    padding: '12px 18px',
    cursor: 'pointer',
    fontSize: 14,
    fontWeight: 500,
    borderBottom: '2px solid transparent',
    transition: 'all 0.15s',
  },
  tabActive: {
    color: '#60a5fa',
    borderBottom: '2px solid #60a5fa',
  },
  main: {
    maxWidth: 1200,
    margin: '0 auto',
    padding: 24,
  },
  card: {
    background: '#1e293b',
    border: '1px solid #334155',
    borderRadius: 10,
    padding: '14px 16px',
    marginBottom: 10,
    transition: 'border-color 0.15s',
  },
  list: { display: 'flex', flexDirection: 'column' },
  empty: {
    textAlign: 'center',
    color: '#6b7280',
    padding: '40px 0',
    fontSize: 15,
  },
  meta: { fontSize: 13, color: '#94a3b8' },
  btn: {
    background: '#2563eb',
    color: '#fff',
    border: 'none',
    borderRadius: 8,
    padding: '8px 18px',
    cursor: 'pointer',
    fontWeight: 600,
    fontSize: 14,
  },
  secondaryBtn: {
    background: '#334155',
    color: '#e2e8f0',
    border: '1px solid #475569',
    borderRadius: 8,
    padding: '7px 14px',
    cursor: 'pointer',
    fontWeight: 500,
    fontSize: 13,
  },
  editBtn: {
    background: '#60a5fa22',
    color: '#60a5fa',
    border: '1px solid #60a5fa',
    borderRadius: 6,
    padding: '3px 10px',
    cursor: 'pointer',
    fontSize: 13,
    fontWeight: 600,
  },
  taskBtn: {
    background: 'transparent',
    color: '#22c55e',
    border: '1px solid #22c55e',
    borderRadius: 6,
    padding: '4px 12px',
    cursor: 'pointer',
  },

  toastContainer: {
    position: 'fixed',
    top: 16,
    right: 16,
    zIndex: 9999,
    display: 'flex',
    flexDirection: 'column',
    gap: 10,
    width: 340,
    pointerEvents: 'none',
  },
  toast: {
    background: '#0b1220',
    color: '#e2e8f0',
    border: '1px solid #334155',
    borderRadius: 10,
    padding: '10px 12px',
    boxShadow: '0 10px 30px rgba(0,0,0,0.35)',
    fontSize: 13,
    pointerEvents: 'auto',
  },

  refreshBtn: {
    background: '#334155',
    color: '#e2e8f0',
    border: '1px solid #475569',
    borderRadius: 10,
    padding: '8px 14px',
    cursor: 'pointer',
    fontWeight: 600,
    transition: 'transform 0.1s',
  },

  formBox: {
    background: '#0b1220',
    border: '1px solid #334155',
    borderRadius: 12,
    padding: 16,
    marginBottom: 16,
  },
  formGrid: {
    display: 'grid',
    gridTemplateColumns: '1fr 1fr',
    gap: 12,
  },
  label: {
    display: 'flex',
    flexDirection: 'column',
    gap: 6,
    fontSize: 13,
    color: '#cbd5e1',
  },
  input: {
    background: '#111827',
    color: '#e2e8f0',
    border: '1px solid #334155',
    borderRadius: 8,
    padding: '8px 10px',
    outline: 'none',
  },
  textarea: {
    background: '#111827',
    color: '#e2e8f0',
    border: '1px solid #334155',
    borderRadius: 8,
    padding: '8px 10px',
    outline: 'none',
    width: '100%',
    resize: 'vertical',
  },

  modalOverlay: {
    position: 'fixed',
    top: 0,
    left: 0,
    right: 0,
    bottom: 0,
    background: 'rgba(0,0,0,0.6)',
    display: 'flex',
    justifyContent: 'center',
    alignItems: 'center',
    zIndex: 10000,
  },
  modalBox: {
    background: '#0b1220',
    border: '1px solid #334155',
    borderRadius: 12,
    padding: 16,
    width: 520,
    maxWidth: '90vw',
    color: '#e2e8f0',
  },
  delBtn: {
    background: '#ef444422',
    color: '#ef4444',
    border: '1px solid #ef4444',
    borderRadius: 8,
    padding: '4px 10px',
    cursor: 'pointer',
    fontSize: 14,
    fontWeight: 700,
    lineHeight: 1,
  },

  outputBox: {
    marginTop: 8,
    background: '#0b1220',
    border: '1px solid #334155',
    borderRadius: 12,
    padding: 12,
    whiteSpace: 'pre-wrap',
    wordBreak: 'break-word',
    fontSize: 12,
    color: '#e2e8f0',
  },

  statBox: {
    textAlign: 'center',
  },
};