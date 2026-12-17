import { useState } from 'react'
import { Link, useSearchParams } from 'react-router'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { api } from '../api/client'
import type { Alert } from '../api/types'
import { ErrorBox } from '../components/Field'
import { Icon } from '../components/Icon'
import { AlertStatusBadge } from '../components/Status'
import { findSensor, formatDateTime, formatValue } from '../lib/format'
import { useAlerts, useDevices, useModes } from '../lib/queries'
import { ALERT_ORIGINS, alertOrigin, originLabel } from '../lib/alertOrigin'

const filters = [
  { key: 'active', label: 'Aktywne' },
  { key: 'open', label: 'Otwarte' },
  { key: 'resolved', label: 'Zakończone' },
  { key: 'all', label: 'Wszystkie' },
]

export function AlertsPage() {
  const [params, setParams] = useSearchParams()
  const status = params.get('status') ?? 'active'
  const deviceFilter = params.get('device') ?? ''
  const [search, setSearch] = useState('')
  const [source, setSource] = useState('')
  const setParam = (key: string, value: string) =>
    setParams((current) => {
      const next = new URLSearchParams(current)
      if (value) next.set(key, value)
      else next.delete(key)
      return next
    })
  const setStatus = (value: string) => setParam('status', value === 'active' ? '' : value)
  const queryClient = useQueryClient()
  const { data: all, error } = useAlerts(status, deviceFilter || undefined)
  const needle = search.trim().toLowerCase()
  const { data: devices } = useDevices()
  const { data: modes } = useModes()

  const alerts = all?.filter(
    (a) =>
      (!source || alertOrigin(a) === source) &&
      (!needle ||
        [a.message, a.sensor, a.deviceId, devices?.find((d) => d.id === a.deviceId)?.name ?? ''].some((v) =>
          v.toLowerCase().includes(needle),
        )),
  )

  const acknowledge = useMutation({
    mutationFn: (id: string) => api<Alert>(`/alerts/${id}/acknowledge`, { method: 'POST' }),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['alerts'] }),
  })

  return (
    <>
      <div className="page-head">
        <h1>Alerty</h1>
      </div>
      <div className="toolbar toolbar-wrap">
        <div className="segmented" role="group" aria-label="Status">
          {filters.map((f) => (
            <button key={f.key} className={f.key === status ? 'active' : ''} onClick={() => setStatus(f.key)}>
              {f.label}
            </button>
          ))}
        </div>
        <select aria-label="Urządzenie" value={deviceFilter} onChange={(e) => setParam('device', e.target.value)}>
          <option value="">Wszystkie urządzenia</option>
          {devices?.map((d) => (
            <option key={d.id} value={d.id}>
              {d.name}
            </option>
          ))}
        </select>
        <select aria-label="Źródło" value={source} onChange={(e) => setSource(e.target.value)}>
          <option value="">Każde źródło</option>
          {ALERT_ORIGINS.map((o) => (
            <option key={o.key} value={o.key} title={o.hint}>
              {o.label}
            </option>
          ))}
        </select>
        <label className="search">
          <Icon name="search" />
          <input
            type="search"
            placeholder="Szukaj w alertach…"
            aria-label="Szukaj w alertach"
            value={search}
            onChange={(e) => setSearch(e.target.value)}
          />
        </label>
        {alerts && <span className="muted toolbar-end">{alerts.length} wyników</span>}
      </div>
      <ErrorBox error={error ?? acknowledge.error} />
      <div className="card table-scroll flush">
        <table className="table">
          <thead>
            <tr>
              <th>Status</th>
              <th>Urządzenie</th>
              <th>Opis</th>
              <th>Źródło</th>
              <th className="num">Wartość skrajna</th>
              <th>Początek</th>
              <th>Koniec</th>
              <th />
            </tr>
          </thead>
          <tbody>
            {alerts?.length === 0 && (
              <tr>
                <td colSpan={8} className="empty">
                  Brak alertów.
                </td>
              </tr>
            )}
            {alerts?.map((a) => {
              const device = devices?.find((d) => d.id === a.deviceId)
              const unit = device ? findSensor(modes, device.mode, a.sensor)?.unit : undefined
              return (
                <tr key={a.id}>
                  <td>
                    <AlertStatusBadge status={a.status} />
                  </td>
                  <td>
                    <Link to={`/devices/${encodeURIComponent(a.deviceId)}`}>{device?.name ?? a.deviceId}</Link>
                  </td>
                  <td>{a.message}</td>
                  <td title={ALERT_ORIGINS.find((o) => o.key === alertOrigin(a))?.hint}>{originLabel(a)}</td>
                  <td className="num">{formatValue(a.peakValue, unit)}</td>
                  <td>{formatDateTime(a.startedAt)}</td>
                  <td>{a.resolvedAt ? formatDateTime(a.resolvedAt) : '—'}</td>
                  <td>
                    {a.status === 'open' && (
                      <button
                        className="btn btn-ghost btn-small"
                        onClick={() => acknowledge.mutate(a.id)}
                        disabled={acknowledge.isPending}
                      >
                        Potwierdź
                      </button>
                    )}
                  </td>
                </tr>
              )
            })}
          </tbody>
        </table>
      </div>
    </>
  )
}
