import { useState } from 'react'
import { Link } from 'react-router'
import { useQueries } from '@tanstack/react-query'
import { api } from '../api/client'
import type { Alert, ModeReport } from '../api/types'
import { ErrorBox } from '../components/Field'
import { Icon } from '../components/Icon'
import { AlertStatusBadge } from '../components/Status'
import { TimeRangePicker } from '../components/TimeRangePicker'
import { formatDateTime, formatValue, plural } from '../lib/format'
import { downloadCsv } from '../lib/download'
import type { Cell } from '../lib/csv'
import { useStoredState, useTimeRange } from '../lib/hooks'
import { useAlerts, useDevices, useModes } from '../lib/queries'
import { resolveRange, type TimeRange } from '../lib/timeRange'

const SECTIONS = [
  { key: 'summary', label: 'Podsumowanie' },
  { key: 'sensors', label: 'Czujniki' },
  { key: 'devices', label: 'Urządzenia' },
  { key: 'alerts', label: 'Historia alertów' },
] as const
type Section = (typeof SECTIONS)[number]['key']

interface ReportConfig {
  title: string
  note: string
  /** Empty: every mode. */
  modes: string[]
  sections: Section[]
}

interface Template {
  name: string
  config: ReportConfig
  range: TimeRange
}

const DEFAULT_CONFIG: ReportConfig = {
  title: 'Raport z pracy urządzeń',
  note: '',
  modes: [],
  sections: ['summary', 'sensors', 'devices', 'alerts'],
}

/** Alerts listed in the history, newest first; more would make the printout unreadable. */
const MAX_ALERTS = 200

const sourceLabel = { threshold: 'Próg', ai: 'AI' }
const toggle = <T,>(list: T[], item: T) => (list.includes(item) ? list.filter((x) => x !== item) : [...list, item])

/**
 * Reports: one document for a period and chosen modes, built from GET /reports/{mode}. What it
 * contains is set on the page and can be kept as a named template; it is printed to PDF by the
 * browser (print stylesheet) or exported to CSV.
 */
export function ReportsPage() {
  const time = useTimeRange('now-7d')
  const { data: modes } = useModes()
  const { data: devices } = useDevices()
  const [config, setConfig] = useStoredState<ReportConfig>('enviromapper.report', DEFAULT_CONFIG)
  // shortcut: templates live in this browser's localStorage; move them to the API with the server-side dashboards (PRACAINYNI-106).
  const [store, setStore] = useStoredState<{ list: Template[] }>('enviromapper.reportTemplates', { list: [] })
  const [editing, setEditing] = useState(true)
  const set = <K extends keyof ReportConfig>(key: K, value: ReportConfig[K]) => setConfig({ ...config, [key]: value })

  const range = resolveRange(time.range)
  const chosen = (modes ?? []).filter((m) => config.modes.length === 0 || config.modes.includes(m.key))
  const reports = useQueries({
    queries: chosen.map((m) => ({
      queryKey: ['report', m.key, time.range.from, time.range.to],
      queryFn: () => {
        const r = resolveRange(time.range)
        if (!r) throw new Error('Nieprawidłowy zakres czasu.')
        const q = new URLSearchParams({ from: new Date(r.from).toISOString(), to: new Date(r.to).toISOString() })
        return api<ModeReport>(`/reports/${m.key}?${q}`)
      },
      enabled: Boolean(range),
    })),
  })
  const loaded = reports.flatMap((r) => (r.data ? [r.data] : []))
  const error = reports.find((r) => r.error)?.error
  const generatedAt = Math.max(0, ...reports.map((r) => r.dataUpdatedAt))

  // shortcut: the API filters alerts by status only, so the period is cut here; add from/to to GET /alerts when history grows.
  const { data: allAlerts } = useAlerts('all')
  const deviceMode = new Map(devices?.map((d) => [d.id, d.mode]))
  const deviceName = new Map(devices?.map((d) => [d.id, d.name]))
  const alerts = (allAlerts ?? [])
    .filter((a) => {
      const t = new Date(a.startedAt).getTime()
      const mode = deviceMode.get(a.deviceId)
      return range && t >= range.from && t <= range.to && chosen.some((m) => m.key === mode)
    })
    .sort((a, b) => b.startedAt.localeCompare(a.startedAt))
  const has = (s: Section) => config.sections.includes(s)

  const saveTemplate = () => {
    const name = window.prompt('Nazwa szablonu', config.title)?.trim()
    if (!name) return
    setStore({ list: [...store.list.filter((t) => t.name !== name), { name, config, range: time.range }] })
  }
  const applyTemplate = (name: string) => {
    const t = store.list.find((x) => x.name === name)
    if (!t) return
    setConfig({ ...DEFAULT_CONFIG, ...t.config })
    time.setRange(t.range)
  }

  const exportCsv = () => {
    const rows: Cell[][] = [
      [
        'Tryb',
        'Urządzenie',
        'ID',
        'Lokalizacja',
        'Czujnik',
        'Jednostka',
        'Odczyty',
        'Średnia',
        'Min',
        'Max',
        'Alerty',
        'Otwarte alerty',
      ],
    ]
    for (const r of loaded) {
      for (const d of r.devices) {
        if (d.sensors.length === 0)
          rows.push([r.label, d.name, d.id, d.location, '', '', 0, null, null, null, d.alerts.total, d.alerts.open])
        for (const s of d.sensors) {
          rows.push([
            r.label,
            d.name,
            d.id,
            d.location,
            s.label,
            s.unit,
            s.count,
            s.avg,
            s.min,
            s.max,
            d.alerts.total,
            d.alerts.open,
          ])
        }
      }
    }
    if (has('alerts')) {
      rows.push([], ['Start', 'Urządzenie', 'Czujnik', 'Źródło', 'Komunikat', 'Status', 'Koniec'])
      for (const a of alerts) {
        rows.push([
          a.startedAt,
          deviceName.get(a.deviceId) ?? a.deviceId,
          a.sensor,
          sourceLabel[a.source],
          a.message,
          a.status,
          a.resolvedAt,
        ])
      }
    }
    downloadCsv(`raport_${new Date().toISOString().slice(0, 10)}`, rows)
  }

  return (
    <>
      <div className="page-head no-print">
        <div>
          <h1>Raporty</h1>
          <p className="muted">Zestawienie pomiarów i alertów za wybrany okres, do druku, PDF albo CSV.</p>
        </div>
      </div>

      <div className="toolbar toolbar-wrap toolbar-sticky no-print">
        <TimeRangePicker {...time} />
        {store.list.length > 0 && (
          <select aria-label="Szablon" value="" onChange={(e) => applyTemplate(e.target.value)}>
            <option value="">Wczytaj szablon…</option>
            {store.list.map((t) => (
              <option key={t.name} value={t.name}>
                {t.name}
              </option>
            ))}
          </select>
        )}
        <span className="toolbar-spacer" />
        <button className="btn btn-ghost" aria-expanded={editing} onClick={() => setEditing(!editing)}>
          <Icon name="settings" /> {editing ? 'Ukryj ustawienia' : 'Dostosuj'}
        </button>
        <button className="btn btn-ghost" disabled={loaded.length === 0} onClick={exportCsv}>
          <Icon name="download" /> CSV
        </button>
        <button className="btn btn-primary" disabled={loaded.length === 0} onClick={() => window.print()}>
          Drukuj / PDF
        </button>
      </div>

      {editing && (
        <section className="card report-config no-print" aria-label="Ustawienia raportu">
          <div className="report-config-grid">
            <label className="field">
              <span className="field-label">Tytuł</span>
              <input value={config.title} onChange={(e) => set('title', e.target.value)} />
            </label>
            <fieldset className="field">
              <legend className="field-label">Tryby</legend>
              <div className="chips">
                {modes?.map((m) => (
                  <label key={m.key} className={`chip ${config.modes.includes(m.key) ? 'active' : ''}`}>
                    <input
                      type="checkbox"
                      className="visually-hidden"
                      checked={config.modes.includes(m.key)}
                      onChange={() => set('modes', toggle(config.modes, m.key))}
                    />
                    {m.label}
                  </label>
                ))}
              </div>
              <span className="field-hint">Bez zaznaczenia: wszystkie tryby.</span>
            </fieldset>
            <fieldset className="field">
              <legend className="field-label">Sekcje</legend>
              <div className="chips">
                {SECTIONS.map((s) => (
                  <label key={s.key} className={`chip ${has(s.key) ? 'active' : ''}`}>
                    <input
                      type="checkbox"
                      className="visually-hidden"
                      checked={has(s.key)}
                      onChange={() => set('sections', toggle(config.sections, s.key))}
                    />
                    {s.label}
                  </label>
                ))}
              </div>
            </fieldset>
            <label className="field report-config-note">
              <span className="field-label">Uwagi na początku raportu</span>
              <textarea rows={2} value={config.note} onChange={(e) => set('note', e.target.value)} />
            </label>
          </div>
          <div className="report-config-actions">
            <button className="btn btn-ghost btn-small" onClick={saveTemplate}>
              Zapisz jako szablon
            </button>
            {store.list.map((t) => (
              <span key={t.name} className="chip">
                {t.name}
                <button
                  className="chip-remove"
                  aria-label={`Usuń szablon ${t.name}`}
                  onClick={() => setStore({ list: store.list.filter((x) => x.name !== t.name) })}
                >
                  <Icon name="x" />
                </button>
              </span>
            ))}
            <button className="btn btn-ghost btn-small" onClick={() => setConfig(DEFAULT_CONFIG)}>
              Przywróć domyślne
            </button>
          </div>
        </section>
      )}

      <ErrorBox error={error} />
      {!range ? (
        <p className="field-error">Zakres czasu jest nieprawidłowy.</p>
      ) : (
        <article className="report">
          <header className="report-head">
            <h2>{config.title || 'Raport'}</h2>
            <p className="muted">
              {formatDateTime(range.from)} – {formatDateTime(range.to)}
              {chosen.length > 0 &&
                chosen.length < (modes?.length ?? 0) &&
                `, tryby: ${chosen.map((m) => m.label).join(', ')}`}
            </p>
            {config.note && <p className="report-note">{config.note}</p>}
          </header>

          {chosen.length > 0 && loaded.length < chosen.length && !error && <p className="muted">Wczytywanie…</p>}

          {loaded.map((r) => (
            <ModeSection key={r.mode} report={r} has={has} />
          ))}

          {has('alerts') && loaded.length > 0 && (
            <section className="report-section">
              <h3>Historia alertów</h3>
              {alerts.length === 0 ? (
                <p className="muted">W tym okresie nie było alertów.</p>
              ) : (
                <>
                  <div className="table-scroll">
                    <table className="table">
                      <thead>
                        <tr>
                          <th>Początek</th>
                          <th>Urządzenie</th>
                          <th>Źródło</th>
                          <th>Komunikat</th>
                          <th>Status</th>
                          <th>Koniec</th>
                        </tr>
                      </thead>
                      <tbody>
                        {alerts.slice(0, MAX_ALERTS).map((a: Alert) => (
                          <tr key={a.id}>
                            <td className="nowrap">{formatDateTime(a.startedAt)}</td>
                            <td>
                              <Link to={`/devices/${encodeURIComponent(a.deviceId)}`}>
                                {deviceName.get(a.deviceId) ?? a.deviceId}
                              </Link>
                            </td>
                            <td>{sourceLabel[a.source]}</td>
                            <td>{a.message}</td>
                            <td>
                              <AlertStatusBadge status={a.status} />
                            </td>
                            <td className="nowrap">{a.resolvedAt ? formatDateTime(a.resolvedAt) : '—'}</td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                  {alerts.length > MAX_ALERTS && (
                    <p className="field-hint">
                      Pokazano {MAX_ALERTS} najnowszych z {alerts.length}; pełna lista jest w eksporcie CSV.
                    </p>
                  )}
                </>
              )}
            </section>
          )}
          {generatedAt > 0 && (
            <footer className="report-foot muted small">
              Dane pobrano {formatDateTime(generatedAt)} z EnviroMapper.
            </footer>
          )}
        </article>
      )}
    </>
  )
}

function ModeSection({ report: r, has }: { report: ModeReport; has: (s: Section) => boolean }) {
  const readings = r.sensors.reduce((sum, s) => sum + s.count, 0)
  const silent = r.devices.filter((d) => d.sensors.length === 0)
  return (
    <section className="report-section">
      <h3>{r.label}</h3>
      {has('summary') && (
        <p className="report-summary">
          {plural(r.devices.length, 'urządzenie', 'urządzenia', 'urządzeń')},{' '}
          {plural(readings, 'odczyt', 'odczyty', 'odczytów')}.{' '}
          {r.alerts.total === 0
            ? 'Bez alertów.'
            : `Alerty: ${r.alerts.total} (z progów ${r.alerts.threshold}, z AI ${r.alerts.ai}), nadal otwarte: ${r.alerts.open}.`}
          {silent.length > 0 && ` Bez odczytów w tym okresie: ${silent.map((d) => d.name).join(', ')}.`}
        </p>
      )}
      {has('sensors') && r.sensors.length > 0 && (
        <div className="table-scroll">
          <table className="table">
            <thead>
              <tr>
                <th>Czujnik</th>
                <th className="num">Odczyty</th>
                <th className="num">Średnia</th>
                <th className="num">Min</th>
                <th className="num">Max</th>
              </tr>
            </thead>
            <tbody>
              {r.sensors.map((s) => (
                <tr key={s.sensor}>
                  <td>{s.label}</td>
                  <td className="num">{s.count.toLocaleString('pl')}</td>
                  <td className="num">{formatValue(s.avg, s.unit)}</td>
                  <td className="num">{formatValue(s.min, s.unit)}</td>
                  <td className="num">{formatValue(s.max, s.unit)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {has('devices') && r.devices.length > 0 && (
        <div className="table-scroll">
          <table className="table">
            <thead>
              <tr>
                <th>Urządzenie</th>
                {r.sensors.map((s) => (
                  <th key={s.sensor} className="num">
                    {s.label} (śr.)
                  </th>
                ))}
                <th className="num">Alerty</th>
              </tr>
            </thead>
            <tbody>
              {r.devices.map((d) => (
                <tr key={d.id}>
                  <td>
                    <Link to={`/devices/${encodeURIComponent(d.id)}`}>{d.name}</Link>
                    {d.location && <span className="muted small"> {d.location}</span>}
                  </td>
                  {r.sensors.map((s) => {
                    const own = d.sensors.find((x) => x.sensor === s.sensor)
                    return (
                      <td key={s.sensor} className="num">
                        {own ? formatValue(own.avg, own.unit) : '—'}
                      </td>
                    )
                  })}
                  <td className="num">
                    {d.alerts.total}
                    {d.alerts.open > 0 && <span className="report-open"> ({d.alerts.open} otw.)</span>}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  )
}
