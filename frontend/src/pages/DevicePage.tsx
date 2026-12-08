import { useEffect, useState } from 'react'
import { Link, useParams } from 'react-router'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '../api/client'
import type { Device, ReadingsResult, SensorInfo, Threshold } from '../api/types'
import { useAuth } from '../auth/AuthContext'
import { ErrorBox } from '../components/Field'
import { SensorChart } from '../components/SensorChart'
import { AlertStatusBadge, ModeBadge, OnlineBadge } from '../components/Status'
import { useLive } from '../live/LiveTelemetry'
import { formatAgo, formatDateTime, formatValue, isOnline, modeLabel } from '../lib/format'
import { useAlerts, useModes } from '../lib/queries'

const ranges = [
  { key: '1h', label: '1 h', ms: 3600_000 },
  { key: '6h', label: '6 h', ms: 6 * 3600_000 },
  { key: '24h', label: '24 h', ms: 24 * 3600_000 },
  { key: '7d', label: '7 dni', ms: 7 * 24 * 3600_000 },
  { key: '30d', label: '30 dni', ms: 30 * 24 * 3600_000 },
]

export function DevicePage() {
  const { id = '' } = useParams()
  const { user } = useAuth()
  const queryClient = useQueryClient()
  const { subscribe } = useLive()
  const { data: modes } = useModes()
  const [range, setRange] = useState(ranges[0])

  const device = useQuery({
    queryKey: ['devices', id],
    queryFn: () => api<Device>(`/devices/${encodeURIComponent(id)}`),
  })
  const thresholds = useQuery({
    queryKey: ['thresholds', id],
    queryFn: () => api<Threshold[]>(`/devices/${encodeURIComponent(id)}/thresholds`),
  })
  const readings = useQuery({
    queryKey: ['readings', id, range.key],
    queryFn: () => {
      const to = new Date()
      const from = new Date(to.getTime() - range.ms)
      const query = new URLSearchParams({ from: from.toISOString(), to: to.toISOString() })
      return api<ReadingsResult>(`/devices/${encodeURIComponent(id)}/readings?${query}`)
    },
    refetchInterval: range.ms <= 6 * 3600_000 ? false : 5 * 60_000,
  })
  const alerts = useAlerts('all', id)

  // Live: refresh the short ranges when a new reading of this device arrives (cheap: <= 500 points).
  useEffect(
    () =>
      subscribe((reading) => {
        if (reading.deviceId !== id) return
        queryClient.invalidateQueries({ queryKey: ['devices', id] })
        if (range.ms <= 6 * 3600_000) queryClient.invalidateQueries({ queryKey: ['readings', id, range.key] })
      }),
    [subscribe, queryClient, id, range],
  )

  if (device.error) return <ErrorBox error={device.error} />
  if (!device.data) return <p className="muted">Wczytywanie…</p>
  const d = device.data
  const sensors = modes?.find((m) => m.key === d.mode)?.sensors ?? []

  return (
    <>
      <p className="crumbs">
        <Link to="/">Urządzenia</Link> / {d.name}
      </p>
      <div className="page-head">
        <div>
          <h1>{d.name}</h1>
          <p className="muted">
            <code>{d.id}</code> · {d.location ?? 'bez lokalizacji'} · ostatni odczyt {formatAgo(d.lastSeen)}
          </p>
        </div>
        <div className="row">
          <ModeBadge label={modeLabel(modes, d.mode)} />
          <OnlineBadge online={isOnline(d.lastSeen)} />
        </div>
      </div>
      {d.description && <p>{d.description}</p>}

      <div className="toolbar">
        <div className="segmented" role="group" aria-label="Zakres czasu">
          {ranges.map((r) => (
            <button key={r.key} className={r.key === range.key ? 'active' : ''} onClick={() => setRange(r)}>
              {r.label}
            </button>
          ))}
        </div>
        {readings.isFetching && <span className="muted">odświeżanie…</span>}
      </div>

      <ErrorBox error={readings.error} />
      {readings.data ? (
        <div className="charts">
          {sensors.map((s) => (
            <SensorChart
              key={s.key}
              sensor={s}
              points={readings.data.series.find((x) => x.sensor === s.key)?.points ?? []}
              threshold={thresholds.data?.find((t) => t.sensor === s.key)}
              from={new Date(readings.data.from).getTime()}
              to={new Date(readings.data.to).getTime()}
              bucketSeconds={readings.data.bucketSeconds}
            />
          ))}
        </div>
      ) : (
        !readings.error && <p className="muted">Wczytywanie odczytów…</p>
      )}

      <div className="two-col">
        <ThresholdsCard
          deviceId={d.id}
          sensors={sensors}
          thresholds={thresholds.data ?? []}
          editable={user?.role === 'Admin'}
        />
        <section className="card">
          <h2>Alerty urządzenia</h2>
          {alerts.data?.length === 0 && <p className="muted">Brak alertów.</p>}
          <ul className="list">
            {alerts.data?.slice(0, 10).map((a) => (
              <li key={a.id}>
                <AlertStatusBadge status={a.status} /> {a.message}
                <div className="muted small">{formatDateTime(a.startedAt)}</div>
              </li>
            ))}
          </ul>
          <Link to="/alerts">Wszystkie alerty →</Link>
        </section>
      </div>
    </>
  )
}

type Draft = Record<string, { min: string; max: string; enabled: boolean }>

function toDraft(sensors: SensorInfo[], thresholds: Threshold[]): Draft {
  return Object.fromEntries(
    sensors.map((s) => {
      const t = thresholds.find((x) => x.sensor === s.key)
      return [s.key, { min: t?.min?.toString() ?? '', max: t?.max?.toString() ?? '', enabled: t?.enabled ?? true }]
    }),
  )
}

function ThresholdsCard({
  deviceId,
  sensors,
  thresholds,
  editable,
}: {
  deviceId: string
  sensors: SensorInfo[]
  thresholds: Threshold[]
  editable: boolean
}) {
  const queryClient = useQueryClient()
  const [editing, setEditing] = useState(false)
  const [draft, setDraft] = useState<Draft>({})

  const save = useMutation({
    mutationFn: (body: Threshold[]) =>
      api<Threshold[]>(`/devices/${encodeURIComponent(deviceId)}/thresholds`, { method: 'PUT', json: body }),
    onSuccess: (saved) => {
      queryClient.setQueryData(['thresholds', deviceId], saved)
      queryClient.invalidateQueries({ queryKey: ['alerts'] })
      setEditing(false)
    },
  })

  const parse = (v: string) => (v.trim() === '' ? null : Number(v.replace(',', '.')))
  const submit = () =>
    save.mutate(
      Object.entries(draft)
        .map(([sensor, t]) => ({ sensor, min: parse(t.min), max: parse(t.max), enabled: t.enabled }))
        .filter((t) => t.min !== null || t.max !== null),
    )

  return (
    <section className="card">
      <div className="card-head">
        <h2>Progi alarmowe</h2>
        {editable && !editing && (
          <button
            className="btn btn-ghost btn-small"
            onClick={() => {
              setDraft(toDraft(sensors, thresholds))
              setEditing(true)
            }}
          >
            Edytuj
          </button>
        )}
      </div>
      <ErrorBox error={save.error} />
      <table className="table">
        <thead>
          <tr>
            <th>Czujnik</th>
            <th className="num">Min</th>
            <th className="num">Max</th>
            <th>Aktywny</th>
          </tr>
        </thead>
        <tbody>
          {sensors.map((s) => {
            const t = thresholds.find((x) => x.sensor === s.key)
            const row = draft[s.key]
            return (
              <tr key={s.key}>
                <td>
                  {s.label} <span className="muted">({s.unit})</span>
                </td>
                {editing && row ? (
                  <>
                    <td className="num">
                      <input
                        className="input-small"
                        inputMode="decimal"
                        value={row.min}
                        placeholder="—"
                        onChange={(e) => setDraft({ ...draft, [s.key]: { ...row, min: e.target.value } })}
                      />
                    </td>
                    <td className="num">
                      <input
                        className="input-small"
                        inputMode="decimal"
                        value={row.max}
                        placeholder="—"
                        onChange={(e) => setDraft({ ...draft, [s.key]: { ...row, max: e.target.value } })}
                      />
                    </td>
                    <td>
                      <input
                        type="checkbox"
                        checked={row.enabled}
                        onChange={(e) => setDraft({ ...draft, [s.key]: { ...row, enabled: e.target.checked } })}
                      />
                    </td>
                  </>
                ) : (
                  <>
                    <td className="num">{t?.min != null ? formatValue(t.min) : '—'}</td>
                    <td className="num">{t?.max != null ? formatValue(t.max) : '—'}</td>
                    <td>{t ? (t.enabled ? 'tak' : 'nie') : '—'}</td>
                  </>
                )}
              </tr>
            )
          })}
        </tbody>
      </table>
      {editing && (
        <div className="row">
          <button className="btn btn-primary" onClick={submit} disabled={save.isPending}>
            Zapisz
          </button>
          <button className="btn btn-ghost" onClick={() => setEditing(false)}>
            Anuluj
          </button>
          <span className="muted small">Puste pola = brak progu.</span>
        </div>
      )}
    </section>
  )
}
