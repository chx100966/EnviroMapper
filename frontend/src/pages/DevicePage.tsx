import { useEffect, useState } from 'react'
import { Link, useParams } from 'react-router'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '../api/client'
import type { Device, SensorInfo, Threshold } from '../api/types'
import { useAuth } from '../auth/AuthContext'
import { ChartPanel, type PanelAi } from '../components/ChartPanel'
import { ErrorBox } from '../components/Field'
import { Icon } from '../components/Icon'
import { AlertStatusBadge, ModeBadge, OnlineBadge } from '../components/Status'
import { TimeRangePicker } from '../components/TimeRangePicker'
import { useLive } from '../live/LiveTelemetry'
import { formatAgo, formatDateTime, formatValue, isOnline, modeLabel } from '../lib/format'
import { useStoredState, useTimeRange } from '../lib/hooks'
import { aiQuery, readingsQuery, useAlerts, useModes } from '../lib/queries'
import { absolute, isRelative, resolveRange } from '../lib/timeRange'

export function DevicePage() {
  const { id = '' } = useParams()
  // Keyed by id: another device remounts the view, so its remembered settings load.
  return <DeviceView key={id} id={id} />
}

function DeviceView({ id }: { id: string }) {
  const { user } = useAuth()
  const queryClient = useQueryClient()
  const { subscribe } = useLive()
  const { data: modes } = useModes()
  const time = useTimeRange('now-1h')
  const { range, setRange } = time
  // Hidden sensor panels, remembered per device.
  const [hiddenPanels, setHiddenPanels] = useStoredState<Record<string, boolean>>(
    `enviromapper.device.${id}.hidden`,
    {},
  )

  const device = useQuery({
    queryKey: ['devices', id],
    queryFn: () => api<Device>(`/devices/${encodeURIComponent(id)}`),
  })
  const thresholds = useQuery({
    queryKey: ['thresholds', id],
    queryFn: () => api<Threshold[]>(`/devices/${encodeURIComponent(id)}/thresholds`),
  })
  const readings = useQuery(readingsQuery(id, range, time.refetchInterval))
  const ai = useQuery(aiQuery(id, range, time.refetchInterval))
  const alerts = useAlerts('all', id)

  // Live: a following window of up to 6 h refetches on each reading of this device (<= 500 points).
  const span = resolveRange(range)
  const followsLive = isRelative(range) && span !== null && span.to - span.from <= 6 * 3600_000
  useEffect(
    () =>
      subscribe((reading) => {
        if (reading.deviceId !== id) return
        queryClient.invalidateQueries({ queryKey: ['devices', id] })
        if (followsLive) {
          queryClient.invalidateQueries({ queryKey: ['readings', id, range.from, range.to] })
          queryClient.invalidateQueries({ queryKey: ['ai', id, range.from, range.to] })
        }
      }),
    [subscribe, queryClient, id, range.from, range.to, followsLive],
  )

  if (device.error) return <ErrorBox error={device.error} />
  if (!device.data) return <p className="muted">Wczytywanie…</p>
  const d = device.data
  const sensors = modes?.find((m) => m.key === d.mode)?.sensors ?? []
  const visible = sensors.filter((s) => !hiddenPanels[s.key])
  // shortcut: one forecast per sensor (the first model's); show several when a sensor gets more models.
  const aiFor = (sensor: string): PanelAi | undefined => {
    if (!ai.data) return undefined
    const forecast = ai.data.predictions.find((p) => p.sensor === sensor)
    return {
      anomalies: ai.data.anomalies
        .filter((a) => a.sensor === sensor)
        .map((a) => ({ time: new Date(a.time).getTime(), score: a.score, model: a.model })),
      forecast: forecast && {
        model: forecast.model,
        points: forecast.points.map((p) => ({ time: new Date(p.time).getTime(), value: p.value })),
      },
    }
  }
  const explore = new URLSearchParams({
    from: range.from,
    to: range.to,
    s: visible.map((s) => `${encodeURIComponent(d.id)}|${encodeURIComponent(s.key)}`).join(','),
  })

  return (
    <>
      <p className="crumbs">
        <Link to="/">Przegląd</Link> / {d.name}
      </p>
      <div className="page-head">
        <div>
          <h1>{d.name}</h1>
          <p className="muted">
            <code>{d.id}</code> · {d.location ?? 'bez lokalizacji'} · ostatni odczyt {formatAgo(d.lastSeen)}
          </p>
          {d.description && <p className="page-desc">{d.description}</p>}
        </div>
        <div className="row">
          <ModeBadge label={modeLabel(modes, d.mode)} />
          <OnlineBadge online={isOnline(d.lastSeen)} />
          {d.activeAlerts > 0 && (
            <span className="badge badge-critical">
              <span aria-hidden>▲</span> {d.activeAlerts} aktywne
            </span>
          )}
        </div>
      </div>

      <div className="toolbar toolbar-sticky">
        <TimeRangePicker {...time} />
        <div className="chips" role="group" aria-label="Widoczne czujniki">
          {sensors.map((s) => (
            <button
              key={s.key}
              className={`chip ${hiddenPanels[s.key] ? '' : 'active'}`}
              aria-pressed={!hiddenPanels[s.key]}
              onClick={() => setHiddenPanels({ ...hiddenPanels, [s.key]: !hiddenPanels[s.key] })}
            >
              {s.label}
            </button>
          ))}
        </div>
        <Link className="btn btn-ghost toolbar-end" to={`/explore?${explore}`}>
          <Icon name="explore" /> Porównaj w eksploratorze
        </Link>
      </div>

      <ErrorBox error={readings.error} />
      {readings.data ? (
        <div className="panels">
          {visible.map((s) => (
            <ChartPanel
              key={s.key}
              title={s.label}
              unit={s.unit}
              series={[
                {
                  key: s.key,
                  label: s.label,
                  color: 'var(--series-1)',
                  points: readings.data.series.find((x) => x.sensor === s.key)?.points ?? [],
                },
              ]}
              threshold={thresholds.data?.find((t) => t.sensor === s.key)}
              from={new Date(readings.data.from).getTime()}
              to={new Date(readings.data.to).getTime()}
              bucketSeconds={readings.data.bucketSeconds}
              storageKey={`enviromapper.panel.${d.mode}.${s.key}`}
              onZoom={(from, to) => setRange(absolute({ from, to }))}
              syncId={`device-${d.id}`}
              fetching={readings.isFetching}
              ai={aiFor(s.key)}
            />
          ))}
          {visible.length === 0 && <p className="card empty">Wszystkie czujniki są ukryte — włącz je powyżej.</p>}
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
          <div className="card-head">
            <h2>Alerty urządzenia</h2>
            <Link to={`/alerts?device=${encodeURIComponent(d.id)}&status=all`}>Wszystkie →</Link>
          </div>
          {alerts.data?.length === 0 && <p className="muted">Brak alertów.</p>}
          <ul className="list">
            {alerts.data?.slice(0, 10).map((a) => (
              <li key={a.id}>
                <AlertStatusBadge status={a.status} /> {a.message}
                <div className="muted small">{formatDateTime(a.startedAt)}</div>
              </li>
            ))}
          </ul>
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
