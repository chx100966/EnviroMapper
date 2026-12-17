import { useState } from 'react'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '../api/client'
import type { DashboardInfo, DashboardRequest } from '../api/types'
import { ChartPanel } from '../components/ChartPanel'
import { ErrorBox } from '../components/Field'
import { Icon } from '../components/Icon'
import { QueryInput } from '../components/QueryInput'
import { AlertStatusBadge } from '../components/Status'
import { TimeRangePicker } from '../components/TimeRangePicker'
import { movePanel, newPanel, PANEL_STATS, PANEL_TYPES, panelsOf, type Panel, type PanelType } from '../lib/dashboards'
import { formatAgo, formatDateTime, formatValue } from '../lib/format'
import { useTimeRange } from '../lib/hooks'
import { parseQuery, QueryError, selectSubjects, statOf } from '../lib/ql'
import { dashboardQuery, useAlerts, useDevices, useModes } from '../lib/queries'
import { absolute, type TimeRange } from '../lib/timeRange'
import { suggestionValues, subjectsOf, useQuerySeries } from '../lib/useQuerySeries'

/** The categorical palette has eight hues; a panel draws at most that many series. */
const MAX_SERIES = 8

interface Draft {
  name: string
  description: string
  shared: boolean
  panels: Panel[]
}

/**
 * One dashboard: panels in a two-column grid over one time range, each fed by a query. In edit
 * mode (?edit=1) panels are added, changed, moved and removed, then saved to the server.
 */
export function DashboardViewPage() {
  const { id = '' } = useParams()
  const [params, setParams] = useSearchParams()
  const editing = params.get('edit') === '1'
  const time = useTimeRange('now-6h')
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const { data: dashboard, error, isPending } = useQuery(dashboardQuery(id))
  const [draft, setDraft] = useState<Draft | null>(null)

  const setEditing = (on: boolean) =>
    setParams((current) => {
      const next = new URLSearchParams(current)
      if (on) next.set('edit', '1')
      else next.delete('edit')
      return next
    })

  const save = useMutation({
    mutationFn: (d: Draft) =>
      api<DashboardInfo>(`/dashboards/${encodeURIComponent(id)}`, {
        method: 'PUT',
        json: {
          name: d.name,
          description: d.description.trim() || null,
          shared: d.shared,
          definition: { panels: d.panels },
        } satisfies DashboardRequest,
      }),
    onSuccess: (saved) => {
      queryClient.setQueryData(['dashboards', id], saved)
      queryClient.invalidateQueries({ queryKey: ['dashboards'], exact: true })
      setDraft(null)
      setEditing(false)
    },
  })
  const remove = useMutation({
    mutationFn: () => api<void>(`/dashboards/${encodeURIComponent(id)}`, { method: 'DELETE' }),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['dashboards'] })
      navigate('/dashboards')
    },
  })

  if (isPending) return <p className="muted">Wczytywanie…</p>
  if (!dashboard) return <ErrorBox error={error ?? new Error('Nie ma takiego dashboardu.')} />

  const canEdit = dashboard.canEdit
  const inEdit = editing && canEdit
  // The draft starts from the saved dashboard the first time edit mode shows it.
  const current: Draft = draft ?? {
    name: dashboard.name,
    description: dashboard.description ?? '',
    shared: dashboard.shared,
    panels: panelsOf(dashboard.definition),
  }
  const update = (change: Partial<Draft>) => setDraft({ ...current, ...change })
  const setPanel = (i: number, change: Partial<Panel>) =>
    update({ panels: current.panels.map((p, j) => (j === i ? { ...p, ...change } : p)) })
  const panels = inEdit ? current.panels : panelsOf(dashboard.definition)

  return (
    <>
      <p className="crumbs">
        <Link to="/dashboards">Dashboardy</Link> / {dashboard.name}
      </p>
      <div className="page-head">
        {inEdit ? (
          <div className="dash-edit-head">
            <label className="field">
              <span className="field-label">Nazwa</span>
              <input value={current.name} onChange={(e) => update({ name: e.target.value })} />
            </label>
            <label className="field">
              <span className="field-label">Opis</span>
              <input value={current.description} onChange={(e) => update({ description: e.target.value })} />
            </label>
            <label className="check">
              <input type="checkbox" checked={current.shared} onChange={(e) => update({ shared: e.target.checked })} />
              Udostępnij wszystkim użytkownikom (tylko do odczytu)
            </label>
          </div>
        ) : (
          <div>
            <h1>{dashboard.name}</h1>
            <p className="muted">
              {dashboard.description && `${dashboard.description}. `}
              {dashboard.canEdit ? '' : `Udostępnił: ${dashboard.ownerName}. `}
              Zmieniony {formatAgo(dashboard.updatedAt)}.
            </p>
          </div>
        )}
        {canEdit && (
          <div className="page-actions">
            {inEdit ? (
              <>
                <button
                  className="btn btn-ghost"
                  onClick={() => {
                    if (window.confirm(`Usunąć dashboard „${dashboard.name}”?`)) remove.mutate()
                  }}
                >
                  Usuń
                </button>
                <button
                  className="btn btn-ghost"
                  onClick={() => {
                    setDraft(null)
                    setEditing(false)
                  }}
                >
                  Anuluj
                </button>
                <button className="btn btn-primary" disabled={save.isPending} onClick={() => save.mutate(current)}>
                  <Icon name="check" /> Zapisz
                </button>
              </>
            ) : (
              <button className="btn btn-ghost" onClick={() => setEditing(true)}>
                <Icon name="settings" /> Edytuj
              </button>
            )}
          </div>
        )}
      </div>
      <ErrorBox error={save.error ?? remove.error} />

      <div className="toolbar toolbar-sticky">
        <TimeRangePicker {...time} />
      </div>

      {panels.length === 0 && !inEdit && (
        <div className="card empty">
          <p>Ten dashboard nie ma jeszcze paneli.</p>
          {canEdit && (
            <button className="btn btn-primary" onClick={() => setEditing(true)}>
              Dodaj panele
            </button>
          )}
        </div>
      )}

      <div className="dash-grid">
        {panels.map((p, i) => (
          <div key={p.id} className={`dash-cell ${p.width === 2 ? 'dash-cell-wide' : ''}`}>
            {inEdit && (
              <PanelEditor
                panel={p}
                onChange={(change) => setPanel(i, change)}
                onMove={(direction) => update({ panels: movePanel(current.panels, i, direction) })}
                onRemove={() => update({ panels: current.panels.filter((_, j) => j !== i) })}
                first={i === 0}
                last={i === panels.length - 1}
              />
            )}
            <PanelView
              panel={p}
              range={time.range}
              refetchInterval={time.refetchInterval}
              storageKey={`enviromapper.dash.${id}.${p.id}`}
              onZoom={(from, to) => time.setRange(absolute({ from, to }))}
            />
          </div>
        ))}
      </div>

      {inEdit && (
        <div className="dash-add">
          <span className="muted">Dodaj panel:</span>
          {PANEL_TYPES.map((t) => (
            <button
              key={t.key}
              className="btn btn-ghost btn-small"
              onClick={() => update({ panels: [...current.panels, newPanel(t.key)] })}
            >
              <Icon name="plus" /> {t.label}
            </button>
          ))}
        </div>
      )}
    </>
  )
}

function PanelEditor({
  panel,
  onChange,
  onMove,
  onRemove,
  first,
  last,
}: {
  panel: Panel
  onChange: (change: Partial<Panel>) => void
  onMove: (direction: -1 | 1) => void
  onRemove: () => void
  first: boolean
  last: boolean
}) {
  const { data: devices } = useDevices()
  const { data: modes } = useModes()
  const [query, setQuery] = useState(panel.query)
  let error: QueryError | null = null
  try {
    parseQuery(query)
  } catch (e) {
    if (e instanceof QueryError) error = e
  }
  return (
    <div className="panel-editor">
      <div className="panel-editor-row">
        <select
          aria-label="Rodzaj panelu"
          value={panel.type}
          onChange={(e) => onChange({ type: e.target.value as PanelType })}
        >
          {PANEL_TYPES.map((t) => (
            <option key={t.key} value={t.key}>
              {t.label}
            </option>
          ))}
        </select>
        <input
          aria-label="Tytuł panelu"
          placeholder="Tytuł (opcjonalnie)"
          value={panel.title}
          onChange={(e) => onChange({ title: e.target.value })}
        />
        {panel.type === 'stat' && (
          <select
            aria-label="Pokazywana wartość"
            value={panel.stat}
            onChange={(e) => onChange({ stat: e.target.value as Panel['stat'] })}
          >
            {PANEL_STATS.map((s) => (
              <option key={s.key} value={s.key}>
                {s.label}
              </option>
            ))}
          </select>
        )}
        <select
          aria-label="Szerokość"
          value={panel.width}
          onChange={(e) => onChange({ width: e.target.value === '2' ? 2 : 1 })}
        >
          <option value="1">Połowa</option>
          <option value="2">Cały wiersz</option>
        </select>
        <span className="panel-editor-tools">
          <button
            className="btn btn-ghost btn-icon btn-small"
            aria-label="Przesuń wcześniej"
            disabled={first}
            onClick={() => onMove(-1)}
          >
            <Icon name="chevron-left" />
          </button>
          <button
            className="btn btn-ghost btn-icon btn-small"
            aria-label="Przesuń dalej"
            disabled={last}
            onClick={() => onMove(1)}
          >
            <Icon name="chevron-right" />
          </button>
          <button className="btn btn-ghost btn-icon btn-small" aria-label="Usuń panel" onClick={onRemove}>
            <Icon name="x" />
          </button>
        </span>
      </div>
      <QueryInput
        value={query}
        onChange={(q) => {
          setQuery(q)
          onChange({ query: q })
        }}
        error={error}
        values={suggestionValues(subjectsOf(devices, modes))}
        placeholder={panel.type === 'alerts' ? 'Urządzenia, np. mode:industry (puste: wszystkie)' : undefined}
      />
    </div>
  )
}

function PanelView({
  panel,
  range,
  refetchInterval,
  storageKey,
  onZoom,
}: {
  panel: Panel
  range: TimeRange
  refetchInterval: number | false
  storageKey: string
  onZoom: (from: number, to: number) => void
}) {
  if (panel.type === 'alerts') return <AlertsPanel panel={panel} />
  return (
    <DataPanel panel={panel} range={range} refetchInterval={refetchInterval} storageKey={storageKey} onZoom={onZoom} />
  )
}

function DataPanel({
  panel,
  range,
  refetchInterval,
  storageKey,
  onZoom,
}: {
  panel: Panel
  range: TimeRange
  refetchInterval: number | false
  storageKey: string
  onZoom: (from: number, to: number) => void
}) {
  const result = useQuerySeries(panel.query, range, refetchInterval)
  const title = panel.title || panel.query || 'Panel bez zapytania'

  if (!panel.query.trim()) {
    return (
      <section className="card dash-panel dash-panel-empty">
        <h2 className="dash-panel-title">{title}</h2>
        <p className="muted small">Wpisz zapytanie, np. sensor:temperature | avg by mode.</p>
      </section>
    )
  }
  if (result.queryError || result.error || (!result.loading && result.series.length === 0)) {
    return (
      <section className="card dash-panel">
        <h2 className="dash-panel-title">{title}</h2>
        <p className={result.queryError || result.error ? 'field-error' : 'muted small'}>
          {result.queryError?.message ?? result.error?.message ?? 'Żaden czujnik nie pasuje do zapytania.'}
        </p>
      </section>
    )
  }
  if (!result.window) return <section className="card dash-panel dash-panel-loading" aria-busy="true" />

  const series = result.series.slice(0, MAX_SERIES)
  if (panel.type === 'timeseries') {
    // One unit per chart: series in other units than the first are left out, with a note.
    const unit = series[0].unit
    const same = series.filter((s) => s.unit === unit)
    return (
      <ChartPanel
        title={title}
        subtitle={
          [unit, same.length < series.length && 'serie w innych jednostkach pominięto'].filter(Boolean).join(' · ') ||
          undefined
        }
        unit={unit}
        series={same.map((s, i) => ({
          key: s.key,
          label: s.label,
          color: `var(--series-${i + 1})`,
          points: s.points.map((p) => ({ time: new Date(p.t).toISOString(), avg: p.avg, min: p.min, max: p.max })),
        }))}
        from={result.window.from}
        to={result.window.to}
        bucketSeconds={result.window.bucketSeconds}
        storageKey={storageKey}
        onZoom={onZoom}
        syncId="dashboard"
        fetching={result.fetching}
      />
    )
  }

  if (panel.type === 'stat') {
    const label = PANEL_STATS.find((s) => s.key === panel.stat)?.label.toLowerCase()
    return (
      <section className="card dash-panel">
        <h2 className="dash-panel-title">{title}</h2>
        <div className="dash-stats">
          {series.map((s) => {
            const v = statOf(s.points, panel.stat)
            return (
              <div key={s.key} className="dash-stat">
                <span className="dash-stat-value">{Number.isFinite(v) ? formatValue(v, s.unit) : '—'}</span>
                <span className="muted small">
                  {s.label}, {label}
                </span>
              </div>
            )
          })}
        </div>
      </section>
    )
  }

  return (
    <section className="card dash-panel">
      <h2 className="dash-panel-title">{title}</h2>
      <div className="table-scroll">
        <table className="table">
          <thead>
            <tr>
              <th>Seria</th>
              {PANEL_STATS.map((s) => (
                <th key={s.key} className="num">
                  {s.label}
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {series.map((s) => (
              <tr key={s.key}>
                <td>
                  {s.subject ? <Link to={`/devices/${encodeURIComponent(s.subject.device)}`}>{s.label}</Link> : s.label}
                </td>
                {PANEL_STATS.map((stat) => {
                  const v = statOf(s.points, stat.key)
                  return (
                    <td key={stat.key} className="num">
                      {Number.isFinite(v) ? formatValue(v, s.unit) : '—'}
                    </td>
                  )
                })}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </section>
  )
}

/** Active alerts of the devices the panel's query picks (all devices when it is empty). */
function AlertsPanel({ panel }: { panel: Panel }) {
  const { data: alerts } = useAlerts('active')
  const { data: devices } = useDevices()
  const { data: modes } = useModes()
  let picked: Set<string> | null = null
  let message: string | null = null
  if (panel.query.trim()) {
    try {
      picked = new Set(selectSubjects(parseQuery(panel.query), subjectsOf(devices, modes)).map((s) => s.device))
    } catch (e) {
      message = e instanceof QueryError ? e.message : String(e)
    }
  }
  const name = new Map(devices?.map((d) => [d.id, d.name]))
  const list = (alerts ?? []).filter((a) => !picked || picked.has(a.deviceId))
  return (
    <section className="card dash-panel">
      <h2 className="dash-panel-title">{panel.title || 'Aktywne alerty'}</h2>
      {message ? (
        <p className="field-error">{message}</p>
      ) : list.length === 0 ? (
        <p className="muted small">Brak aktywnych alertów.</p>
      ) : (
        <ul className="dash-alerts">
          {list.slice(0, 20).map((a) => (
            <li key={a.id}>
              <AlertStatusBadge status={a.status} />
              <span>
                <Link to={`/devices/${encodeURIComponent(a.deviceId)}`}>{name.get(a.deviceId) ?? a.deviceId}</Link>:{' '}
                {a.message}
              </span>
              <span className="muted small nowrap">{formatDateTime(a.startedAt)}</span>
            </li>
          ))}
        </ul>
      )}
    </section>
  )
}
