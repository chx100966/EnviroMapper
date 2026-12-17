import { useRef, useState } from 'react'
import {
  Area,
  CartesianGrid,
  ComposedChart,
  Line,
  ReferenceArea,
  ReferenceDot,
  ReferenceLine,
  ResponsiveContainer,
  Tooltip,
  XAxis,
  YAxis,
} from 'recharts'
import type { SeriesPoint, Threshold } from '../api/types'
import { formatAxisTime, formatDateTime, formatValue } from '../lib/format'
import { useStoredState } from '../lib/hooks'
import { Icon } from './Icon'

export interface PanelSeries {
  key: string
  label: string
  color: string
  points: SeriesPoint[]
}

/** Results of the AI models for a single-series panel. */
export interface PanelAi {
  anomalies: { time: number; score: number; model: string }[]
  forecast?: { model: string; points: { time: number; value: number }[] }
}

interface PanelOptions {
  style: 'line' | 'area' | 'step'
  band: boolean
  thresholds: 'off' | 'lines' | 'areas'
  yMin: string
  yMax: string
  height: 's' | 'm' | 'l'
  wide: boolean
  points: boolean
  ai: boolean
}

const defaults: PanelOptions = {
  style: 'line',
  band: true,
  thresholds: 'lines',
  yMin: '',
  yMax: '',
  height: 'm',
  wide: false,
  points: false,
  ai: true,
}

interface Props {
  title: string
  subtitle?: string
  unit: string
  series: PanelSeries[]
  threshold?: Threshold
  from: number
  to: number
  bucketSeconds: number
  /** localStorage key for this panel's display options. */
  storageKey: string
  /** Drag-select on the plot calls this with the selected window. */
  onZoom?: (from: number, to: number) => void
  /** Panels with the same syncId share the hover crosshair. */
  syncId?: string
  fetching?: boolean
  /** Anomalies and forecast of the AI models (single-series panels). */
  ai?: PanelAi
}

type Row = { t: number } & Record<string, number | [number, number] | undefined>

/** Adds the forecast as its own column (f) on its own timestamps. */
function withForecast(rows: Row[], forecast: PanelAi['forecast']): Row[] {
  if (!forecast?.points.length) return rows
  const byTime = new Map(rows.map((r) => [r.t, { ...r }]))
  for (const p of forecast.points) byTime.set(p.time, { ...(byTime.get(p.time) ?? { t: p.time }), f: p.value })
  return [...byTime.values()].sort((a, b) => a.t - b.t)
}

/**
 * Where each anomaly is drawn: on the reading of the bucket that holds it (one marker per bucket,
 * the highest score), or, with no reading there, as a vertical mark at its time (y undefined).
 */
function anomalyMarks(rows: Row[], anomalies: PanelAi['anomalies'], bucketMs: number) {
  const marks = new Map<number, { t: number; y?: number; score: number; model: string }>()
  for (const a of anomalies) {
    const row = rows.find((r) => r.s0 !== undefined && a.time >= r.t && a.time < r.t + bucketMs)
    const t = row?.t ?? a.time
    const current = marks.get(t)
    if (!current || a.score > current.score) {
      marks.set(t, { t, y: row?.s0 as number | undefined, score: a.score, model: a.model })
    }
  }
  return [...marks.values()]
}

interface Stats {
  last: number
  min: number
  max: number
  avg: number
}

function stats(points: SeriesPoint[]): Stats | null {
  if (points.length === 0) return null
  let min = Infinity
  let max = -Infinity
  let sum = 0
  for (const p of points) {
    min = Math.min(min, p.min)
    max = Math.max(max, p.max)
    sum += p.avg
  }
  return { last: points[points.length - 1].avg, min, max, avg: sum / points.length }
}

// Series are keyed by position (s0, s1…): device ids may hold dots, which Recharts reads as paths.
function toRows(series: PanelSeries[]): Row[] {
  const rows = new Map<number, Row>()
  series.forEach((s, i) => {
    for (const p of s.points) {
      const t = new Date(p.time).getTime()
      const row = rows.get(t) ?? { t }
      row[`s${i}`] = p.avg
      row[`b${i}`] = [p.min, p.max]
      rows.set(t, row)
    }
  })
  return [...rows.values()].sort((a, b) => a.t - b.t)
}

function downloadCsv(name: string, series: PanelSeries[], rows: Row[]) {
  const header = ['time', ...series.flatMap((s) => [`${s.label} avg`, `${s.label} min`, `${s.label} max`])]
  const quote = (v: string) => `"${v.replaceAll('"', '""')}"`
  const lines = rows.map((r) =>
    [
      new Date(r.t).toISOString(),
      ...series.flatMap((_, i) => {
        const band = r[`b${i}`] as [number, number] | undefined
        return [r[`s${i}`] ?? '', band?.[0] ?? '', band?.[1] ?? '']
      }),
    ].join(','),
  )
  const blob = new Blob([[header.map(quote).join(','), ...lines].join('\n')], { type: 'text/csv;charset=utf-8' })
  const link = document.createElement('a')
  link.href = URL.createObjectURL(blob)
  link.download = `${name}.csv`
  link.click()
  URL.revokeObjectURL(link.href)
}

const parseLimit = (v: string) =>
  v.trim() === '' || Number.isNaN(Number(v.replace(',', '.'))) ? null : Number(v.replace(',', '.'))
const axisNumber = (v: number) => v.toLocaleString('pl-PL', { maximumFractionDigits: 2 })

/**
 * A Grafana-style time-series panel: line/area/step series with the bucket min-max band, alarm
 * thresholds, a stats legend (last/min/avg/max), drag-to-zoom, table view, CSV export and full
 * screen. Display options are per panel and remembered in the browser.
 */
export function ChartPanel(props: Props) {
  const {
    title,
    subtitle,
    unit,
    series,
    threshold,
    from,
    to,
    bucketSeconds,
    storageKey,
    onZoom,
    syncId,
    fetching,
    ai,
  } = props
  const [options, setOptions] = useStoredState<PanelOptions>(storageKey, defaults)
  const [view, setView] = useState<'chart' | 'table'>('chart')
  const [menu, setMenu] = useState(false)
  const [hidden, setHidden] = useState<Set<string>>(new Set())
  const [selection, setSelection] = useState<{ a: number; b?: number } | null>(null)
  const panel = useRef<HTMLElement>(null)

  const set = <K extends keyof PanelOptions>(key: K, value: PanelOptions[K]) => setOptions({ ...options, [key]: value })
  const single = series.length === 1
  const showAi = Boolean(ai) && single && options.ai
  const baseRows = toRows(series)
  const rows = showAi ? withForecast(baseRows, ai!.forecast) : baseRows
  const marks = showAi ? anomalyMarks(baseRows, ai!.anomalies, bucketSeconds * 1000) : []
  const forecastEnd = showAi ? (ai!.forecast?.points.at(-1)?.time ?? to) : to
  const end = Math.max(to, forecastEnd)
  const firstStats = single ? stats(series[0].points) : null
  const yMin = parseLimit(options.yMin)
  const yMax = parseLimit(options.yMax)
  const limits =
    threshold?.enabled && options.thresholds !== 'off'
      ? [
          ...(threshold.max !== null ? [{ value: threshold.max, kind: 'max' as const }] : []),
          ...(threshold.min !== null ? [{ value: threshold.min, kind: 'min' as const }] : []),
        ]
      : []

  const finishZoom = () => {
    if (selection?.b !== undefined && selection.a !== selection.b && onZoom) {
      onZoom(Math.min(selection.a, selection.b), Math.max(selection.a, selection.b))
    }
    setSelection(null)
  }
  const toggleSeries = (key: string) =>
    setHidden((current) => {
      const next = new Set(current)
      if (next.has(key)) next.delete(key)
      else next.add(key)
      return next
    })

  return (
    <section ref={panel} className={`panel ${options.wide ? 'panel-wide' : ''} ${fetching ? 'is-fetching' : ''}`}>
      <header className="panel-head">
        <div className="panel-title">
          <h3>{title}</h3>
          <p className="muted small">
            {subtitle ?? unit} ·{' '}
            {bucketSeconds >= 60 ? `średnia z ${bucketSeconds / 60} min` : `średnia z ${bucketSeconds} s`}
            {showAi && ai!.anomalies.length > 0 && (
              <span className="panel-ai-count">
                {' '}
                <span aria-hidden>▲</span> {ai!.anomalies.length}{' '}
                {ai!.anomalies.length === 1 ? 'anomalia AI' : 'anomalie AI'}
              </span>
            )}
          </p>
        </div>
        {firstStats && (
          <div className="panel-stats" aria-label="Statystyki zakresu">
            <span className="panel-last">{formatValue(firstStats.last, unit)}</span>
            <span className="muted small">
              min {formatValue(firstStats.min)} · śr {formatValue(firstStats.avg)} · max {formatValue(firstStats.max)}
            </span>
          </div>
        )}
        <div className="panel-actions">
          <button
            className="btn btn-ghost btn-icon btn-small"
            title={view === 'chart' ? 'Pokaż tabelę' : 'Pokaż wykres'}
            aria-label={view === 'chart' ? 'Pokaż tabelę' : 'Pokaż wykres'}
            onClick={() => setView(view === 'chart' ? 'table' : 'chart')}
          >
            <Icon name={view === 'chart' ? 'table' : 'chart'} />
          </button>
          <button
            className="btn btn-ghost btn-icon btn-small"
            title="Eksportuj CSV"
            aria-label="Eksportuj CSV"
            disabled={rows.length === 0}
            onClick={() => downloadCsv(title.replaceAll(/\W+/g, '_'), series, rows)}
          >
            <Icon name="download" />
          </button>
          <button
            className="btn btn-ghost btn-icon btn-small"
            title="Pełny ekran"
            aria-label="Pełny ekran"
            onClick={() =>
              document.fullscreenElement ? document.exitFullscreen() : panel.current?.requestFullscreen()
            }
          >
            <Icon name="expand" />
          </button>
          <div className="menu-anchor">
            <button
              className="btn btn-ghost btn-icon btn-small"
              title="Opcje panelu"
              aria-label="Opcje panelu"
              aria-expanded={menu}
              onClick={() => setMenu(!menu)}
            >
              <Icon name="settings" />
            </button>
            {menu && (
              <>
                <div className="backdrop" onClick={() => setMenu(false)} />
                <div
                  className="dropdown panel-menu"
                  role="dialog"
                  aria-label="Opcje panelu"
                  onKeyDown={(e) => e.key === 'Escape' && setMenu(false)}
                >
                  <label className="field">
                    <span className="field-label">Styl</span>
                    <div className="segmented">
                      {(
                        [
                          ['line', 'Linia'],
                          ['area', 'Obszar'],
                          ['step', 'Schodki'],
                        ] as const
                      ).map(([k, label]) => (
                        <button key={k} className={options.style === k ? 'active' : ''} onClick={() => set('style', k)}>
                          {label}
                        </button>
                      ))}
                    </div>
                  </label>
                  <label className="field">
                    <span className="field-label">Progi alarmowe</span>
                    <div className="segmented">
                      {(
                        [
                          ['off', 'Ukryj'],
                          ['lines', 'Linie'],
                          ['areas', 'Strefy'],
                        ] as const
                      ).map(([k, label]) => (
                        <button
                          key={k}
                          className={options.thresholds === k ? 'active' : ''}
                          onClick={() => set('thresholds', k)}
                        >
                          {label}
                        </button>
                      ))}
                    </div>
                  </label>
                  <label className="field">
                    <span className="field-label">Wysokość</span>
                    <div className="segmented">
                      {(
                        [
                          ['s', 'S'],
                          ['m', 'M'],
                          ['l', 'L'],
                        ] as const
                      ).map(([k, label]) => (
                        <button
                          key={k}
                          className={options.height === k ? 'active' : ''}
                          onClick={() => set('height', k)}
                        >
                          {label}
                        </button>
                      ))}
                    </div>
                  </label>
                  <div className="field">
                    <span className="field-label">Oś Y (puste = auto)</span>
                    <div className="row nowrap">
                      <input
                        className="input-small"
                        inputMode="decimal"
                        placeholder="min"
                        aria-label="Minimum osi Y"
                        value={options.yMin}
                        onChange={(e) => set('yMin', e.target.value)}
                      />
                      <input
                        className="input-small"
                        inputMode="decimal"
                        placeholder="max"
                        aria-label="Maksimum osi Y"
                        value={options.yMax}
                        onChange={(e) => set('yMax', e.target.value)}
                      />
                    </div>
                  </div>
                  <label className="check">
                    <input type="checkbox" checked={options.band} onChange={(e) => set('band', e.target.checked)} />
                    Pasmo min–max w przedziale
                  </label>
                  <label className="check">
                    <input type="checkbox" checked={options.points} onChange={(e) => set('points', e.target.checked)} />
                    Punkty pomiarowe
                  </label>
                  <label className="check">
                    <input type="checkbox" checked={options.wide} onChange={(e) => set('wide', e.target.checked)} />
                    Pełna szerokość
                  </label>
                  {ai && single && (
                    <label className="check">
                      <input type="checkbox" checked={options.ai} onChange={(e) => set('ai', e.target.checked)} />
                      Wyniki AI: anomalie i prognoza
                    </label>
                  )}
                  <button className="btn btn-ghost btn-small" onClick={() => setOptions(defaults)}>
                    Przywróć domyślne
                  </button>
                </div>
              </>
            )}
          </div>
        </div>
      </header>

      {rows.length === 0 ? (
        <p className={`empty panel-body panel-h-${options.height}`}>Brak odczytów w wybranym zakresie.</p>
      ) : view === 'table' ? (
        <div className={`table-scroll panel-body panel-h-${options.height}`}>
          <table className="table">
            <thead>
              <tr>
                <th>Czas</th>
                {series.map((s) =>
                  single ? (
                    <th key={s.key} className="num" colSpan={3}>
                      Średnia · Min · Max
                    </th>
                  ) : (
                    <th key={s.key} className="num">
                      {s.label}
                    </th>
                  ),
                )}
              </tr>
            </thead>
            <tbody>
              {[...rows].reverse().map((r) => (
                <tr key={r.t}>
                  <td className="nowrap">{formatDateTime(r.t)}</td>
                  {series.map((s, i) => {
                    const v = r[`s${i}`] as number | undefined
                    const band = r[`b${i}`] as [number, number] | undefined
                    return single ? (
                      <td key={s.key} className="num" colSpan={3}>
                        {v === undefined
                          ? '—'
                          : `${formatValue(v)} · ${formatValue(band![0])} · ${formatValue(band![1])}`}
                      </td>
                    ) : (
                      <td key={s.key} className="num">
                        {v === undefined ? '—' : formatValue(v)}
                      </td>
                    )
                  })}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ) : (
        <div className={`panel-body panel-chart panel-h-${options.height}`}>
          <ResponsiveContainer width="100%" height="100%">
            <ComposedChart
              data={rows}
              syncId={syncId}
              margin={{ top: 8, right: 12, bottom: 0, left: 0 }}
              onMouseDown={(e) => e?.activeLabel !== undefined && setSelection({ a: Number(e.activeLabel) })}
              onMouseMove={(e) =>
                selection && e?.activeLabel !== undefined && setSelection({ ...selection, b: Number(e.activeLabel) })
              }
              onMouseUp={finishZoom}
              onMouseLeave={() => setSelection(null)}
              style={{ cursor: onZoom ? 'crosshair' : undefined, userSelect: 'none' }}
            >
              <CartesianGrid vertical={false} stroke="var(--grid)" />
              <XAxis
                dataKey="t"
                type="number"
                scale="time"
                domain={[from, end]}
                tickFormatter={(v: number) => formatAxisTime(v, end - from)}
                stroke="var(--axis)"
                tick={{ fill: 'var(--text-secondary)', fontSize: 12 }}
                minTickGap={40}
              />
              <YAxis
                width="auto"
                domain={[yMin ?? 'auto', yMax ?? 'auto']}
                allowDataOverflow={yMin !== null || yMax !== null}
                stroke="var(--axis)"
                tick={{ fill: 'var(--text-secondary)', fontSize: 12 }}
                tickFormatter={axisNumber}
              />
              <Tooltip
                cursor={{ stroke: 'var(--text-secondary)', strokeWidth: 1 }}
                content={({ active, payload }) => {
                  const row = active ? (payload?.[0]?.payload as Row | undefined) : undefined
                  if (!row) return null
                  return (
                    <div className="tooltip">
                      <div className="muted">{formatDateTime(row.t)}</div>
                      {row.f !== undefined && (
                        <div className="tooltip-row">
                          <span className="swatch swatch-dashed" />
                          <span className="tooltip-label">Prognoza</span>
                          <strong>{formatValue(row.f as number, unit)}</strong>
                        </div>
                      )}
                      {marks
                        .filter((m) => m.t === row.t)
                        .map((m) => (
                          <div key="anomaly" className="tooltip-row tooltip-anomaly">
                            <span aria-hidden>▲</span> Anomalia AI, pewność {formatValue(m.score * 100)}%
                            <span className="muted"> ({m.model})</span>
                          </div>
                        ))}
                      {series.map((s, i) => {
                        const v = row[`s${i}`] as number | undefined
                        const band = row[`b${i}`] as [number, number] | undefined
                        if (v === undefined || hidden.has(s.key)) return null
                        return (
                          <div key={s.key} className="tooltip-row">
                            {!single && <span className="swatch" style={{ background: s.color }} />}
                            {!single && <span className="tooltip-label">{s.label}</span>}
                            <strong>{formatValue(v, unit)}</strong>
                            {single && band && (
                              <span className="muted">
                                {' '}
                                (min {formatValue(band[0])} · max {formatValue(band[1])})
                              </span>
                            )}
                          </div>
                        )
                      })}
                    </div>
                  )
                }}
              />
              {limits.map((limit) =>
                options.thresholds === 'areas' ? (
                  <ReferenceArea
                    key={`area-${limit.kind}`}
                    y1={limit.kind === 'max' ? limit.value : undefined}
                    y2={limit.kind === 'min' ? limit.value : undefined}
                    fill="var(--status-critical)"
                    fillOpacity={0.08}
                    ifOverflow="hidden"
                  />
                ) : null,
              )}
              {series.map((s, i) =>
                hidden.has(s.key) ? null : (
                  <Area
                    key={`band-${s.key}`}
                    dataKey={`b${i}`}
                    stroke="none"
                    fill={s.color}
                    fillOpacity={options.band ? 0.12 : 0}
                    type={options.style === 'step' ? 'stepAfter' : 'linear'}
                    isAnimationActive={false}
                    activeDot={false}
                    connectNulls
                  />
                ),
              )}
              {series.map((s, i) =>
                hidden.has(s.key) ? null : options.style === 'area' ? (
                  <Area
                    key={s.key}
                    dataKey={`s${i}`}
                    stroke={s.color}
                    strokeWidth={2}
                    fill={s.color}
                    fillOpacity={single ? 0.18 : 0.08}
                    dot={options.points ? { r: 2, fill: s.color } : false}
                    activeDot={{ r: 4, stroke: 'var(--surface-1)', strokeWidth: 2 }}
                    isAnimationActive={false}
                    connectNulls
                  />
                ) : (
                  <Line
                    key={s.key}
                    dataKey={`s${i}`}
                    type={options.style === 'step' ? 'stepAfter' : 'linear'}
                    stroke={s.color}
                    strokeWidth={2}
                    dot={options.points ? { r: 2, fill: s.color } : false}
                    activeDot={{ r: 4, stroke: 'var(--surface-1)', strokeWidth: 2 }}
                    isAnimationActive={false}
                    connectNulls
                  />
                ),
              )}
              {limits.map((limit) => (
                <ReferenceLine
                  key={limit.kind}
                  y={limit.value}
                  stroke="var(--status-critical)"
                  strokeDasharray="4 3"
                  strokeWidth={1}
                  ifOverflow={yMin !== null || yMax !== null ? 'hidden' : 'extendDomain'}
                  label={{
                    value: `${limit.kind === 'max' ? 'max' : 'min'} ${axisNumber(limit.value)}`,
                    // Label below the upper limit and above the lower one, clear of the axis.
                    position: limit.kind === 'max' ? 'insideTopRight' : 'insideBottomRight',
                    fill: 'var(--text-secondary)',
                    fontSize: 11,
                  }}
                />
              ))}
              {showAi && end > to && (
                <ReferenceArea
                  x1={to}
                  x2={end}
                  fill="var(--surface-3)"
                  fillOpacity={0.6}
                  ifOverflow="hidden"
                  label={{ value: 'prognoza', position: 'insideTopLeft', fill: 'var(--text-secondary)', fontSize: 11 }}
                />
              )}
              {showAi && ai!.forecast && (
                <Line
                  dataKey="f"
                  stroke="var(--series-2)"
                  strokeWidth={2}
                  strokeDasharray="5 4"
                  dot={false}
                  activeDot={{ r: 4, stroke: 'var(--surface-1)', strokeWidth: 2 }}
                  isAnimationActive={false}
                  connectNulls
                />
              )}
              {marks.map((m) =>
                m.y === undefined ? (
                  <ReferenceLine
                    key={`anomaly-${m.t}`}
                    x={m.t}
                    stroke="var(--status-critical)"
                    strokeDasharray="2 3"
                    strokeOpacity={0.7}
                  />
                ) : (
                  <ReferenceDot
                    key={`anomaly-${m.t}`}
                    x={m.t}
                    y={m.y}
                    r={5}
                    fill="var(--status-critical)"
                    stroke="var(--surface-1)"
                    strokeWidth={2}
                    ifOverflow="extendDomain"
                  />
                ),
              )}
              {selection?.b !== undefined && (
                <ReferenceArea
                  x1={selection.a}
                  x2={selection.b}
                  fill="var(--accent)"
                  fillOpacity={0.12}
                  stroke="var(--accent)"
                  strokeOpacity={0.4}
                />
              )}
            </ComposedChart>
          </ResponsiveContainer>
        </div>
      )}

      {showAi && view === 'chart' && (marks.length > 0 || ai!.forecast) && (
        <p className="panel-legend muted small">
          <span>
            <span className="swatch" style={{ background: series[0].color }} /> pomiar
          </span>
          {ai!.forecast && (
            <span>
              <span className="swatch swatch-dashed" /> prognoza ({ai!.forecast.model})
            </span>
          )}
          {marks.length > 0 && (
            <span>
              <span className="legend-anomaly" aria-hidden /> anomalia AI
            </span>
          )}
        </p>
      )}

      {!single && series.length > 0 && (
        <table className="legend-table">
          <thead>
            <tr>
              <th>Seria</th>
              <th className="num">Ostatnia</th>
              <th className="num">Min</th>
              <th className="num">Średnia</th>
              <th className="num">Max</th>
            </tr>
          </thead>
          <tbody>
            {series.map((s) => {
              const st = stats(s.points)
              return (
                <tr key={s.key} className={hidden.has(s.key) ? 'is-hidden' : ''}>
                  <td>
                    <button
                      className="legend-item"
                      onClick={() => toggleSeries(s.key)}
                      aria-pressed={!hidden.has(s.key)}
                      title="Pokaż / ukryj serię"
                    >
                      <span className="swatch" style={{ background: s.color }} />
                      {s.label}
                    </button>
                  </td>
                  <td className="num">{st ? formatValue(st.last) : '—'}</td>
                  <td className="num">{st ? formatValue(st.min) : '—'}</td>
                  <td className="num">{st ? formatValue(st.avg) : '—'}</td>
                  <td className="num">{st ? formatValue(st.max) : '—'}</td>
                </tr>
              )
            })}
          </tbody>
        </table>
      )}
    </section>
  )
}
