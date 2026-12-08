import { useState } from 'react'
import { Link } from 'react-router'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { api } from '../api/client'
import type { Alert } from '../api/types'
import { ErrorBox } from '../components/Field'
import { AlertStatusBadge } from '../components/Status'
import { findSensor, formatDateTime, formatValue } from '../lib/format'
import { useAlerts, useDevices, useModes } from '../lib/queries'

const filters = [
  { key: 'active', label: 'Aktywne' },
  { key: 'open', label: 'Otwarte' },
  { key: 'resolved', label: 'Zakończone' },
  { key: 'all', label: 'Wszystkie' },
]

const sourceLabel = { threshold: 'Próg', ai: 'AI' }

export function AlertsPage() {
  const [status, setStatus] = useState('active')
  const queryClient = useQueryClient()
  const { data: alerts, error } = useAlerts(status)
  const { data: devices } = useDevices()
  const { data: modes } = useModes()

  const acknowledge = useMutation({
    mutationFn: (id: string) => api<Alert>(`/alerts/${id}/acknowledge`, { method: 'POST' }),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['alerts'] }),
  })

  return (
    <>
      <div className="page-head">
        <h1>Alerty</h1>
      </div>
      <div className="toolbar">
        <div className="segmented" role="group" aria-label="Status">
          {filters.map((f) => (
            <button key={f.key} className={f.key === status ? 'active' : ''} onClick={() => setStatus(f.key)}>
              {f.label}
            </button>
          ))}
        </div>
      </div>
      <ErrorBox error={error ?? acknowledge.error} />
      <div className="card table-scroll">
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
                  <td>{sourceLabel[a.source]}</td>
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
