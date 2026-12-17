import { useState } from 'react'
import { Link, useSearchParams } from 'react-router'
import { useQueries } from '@tanstack/react-query'
import { ChartPanel, type PanelSeries } from '../components/ChartPanel'
import { ErrorBox } from '../components/Field'
import { QueryInput } from '../components/QueryInput'
import { Icon } from '../components/Icon'
import { TimeRangePicker } from '../components/TimeRangePicker'
import { findSensor } from '../lib/format'
import { useTimeRange } from '../lib/hooks'
import { readingsQuery, useDevices, useModes } from '../lib/queries'
import { absolute, type TimeRange } from '../lib/timeRange'
import { MAX_QUERY_DEVICES, suggestionValues, useQuerySeries } from '../lib/useQuerySeries'

/** The categorical palette has eight validated hues; a ninth series would need a generated one. */
const MAX_SERIES = 8

interface Selected {
  deviceId: string
  sensor: string
}

const encode = (list: Selected[]) =>
  list.map((s) => `${encodeURIComponent(s.deviceId)}|${encodeURIComponent(s.sensor)}`).join(',')
const decode = (raw: string | null): Selected[] =>
  (raw ?? '')
    .split(',')
    .filter(Boolean)
    .map((part) => {
      const [deviceId, sensor] = part.split('|').map(decodeURIComponent)
      return { deviceId, sensor }
    })
    .filter((s) => s.deviceId && s.sensor)
    .slice(0, MAX_SERIES)

/**
 * Explore: overlay any sensors of any devices over one time range (Grafana "Explore"). Series that
 * share a unit share a panel; different units get their own panels, never a second y-axis.
 * Everything lives in the URL, so a comparison can be bookmarked or sent as a link.
 */
export function ExplorePage() {
  const time = useTimeRange('now-6h')
  const [params, setParams] = useSearchParams()
  const queryMode = params.has('q')
  const setQueryMode = (on: boolean) =>
    setParams((current) => {
      const next = new URLSearchParams(current)
      if (on) next.set('q', next.get('q') ?? '')
      else next.delete('q')
      return next
    })
  const { data: modes } = useModes()
  const { data: devices } = useDevices()
  const selected = decode(params.get('s'))
  const [deviceId, setDeviceId] = useState('')
  const [sensor, setSensor] = useState('')

  const setSelected = (list: Selected[]) =>
    setParams((current) => {
      const next = new URLSearchParams(current)
      if (list.length) next.set('s', encode(list.slice(0, MAX_SERIES)))
      else next.delete('s')
      return next
    })

  const deviceIds = [...new Set(selected.map((s) => s.deviceId))]
  const results = useQueries({
    queries: deviceIds.map((id) => readingsQuery(id, time.range, time.refetchInterval)),
  })
  const byDevice = new Map(deviceIds.map((id, i) => [id, results[i]]))
  const first = results.find((r) => r.data)?.data
  const fetching = results.some((r) => r.isFetching)
  const error = results.find((r) => r.error)?.error

  const device = devices?.find((d) => d.id === deviceId)
  const sensorsOfDevice = modes?.find((m) => m.key === device?.mode)?.sensors ?? []
  const allSensors = [...new Map(modes?.flatMap((m) => m.sensors.map((s) => [s.key, s] as const)) ?? []).values()]
  const has = (s: Selected) => selected.some((x) => x.deviceId === s.deviceId && x.sensor === s.sensor)
  const add = (items: Selected[]) => setSelected([...selected, ...items.filter((s) => !has(s))])

  // Series keep the colour of their position in the selection (hiding one in a legend never repaints).
  const series = selected.map((s, i) => {
    const d = devices?.find((x) => x.id === s.deviceId)
    const info = d ? findSensor(modes, d.mode, s.sensor) : undefined
    const points = byDevice.get(s.deviceId)?.data?.series.find((x) => x.sensor === s.sensor)?.points ?? []
    return {
      ...s,
      unit: info?.unit ?? '',
      sensorLabel: info?.label ?? s.sensor,
      panel: {
        key: `${s.deviceId}|${s.sensor}`,
        label: `${d?.name ?? s.deviceId} · ${info?.label ?? s.sensor}`,
        color: `var(--series-${i + 1})`,
        points,
      } satisfies PanelSeries,
    }
  })
  const groups = new Map<string, typeof series>()
  for (const s of series) groups.set(s.unit, [...(groups.get(s.unit) ?? []), s])

  return (
    <>
      <div className="page-head">
        <div>
          <h1>Eksplorator</h1>
          <p className="muted">Porównuj dowolne czujniki różnych urządzeń na jednej osi czasu.</p>
        </div>
      </div>

      <div className="toolbar toolbar-sticky">
        <TimeRangePicker {...time} />
        <div className="segmented" role="group" aria-label="Sposób wyboru serii">
          <button aria-pressed={!queryMode} onClick={() => setQueryMode(false)}>
            Ręcznie
          </button>
          <button aria-pressed={queryMode} onClick={() => setQueryMode(true)}>
            Zapytanie
          </button>
        </div>
      </div>

      {queryMode ? (
        <QueryExplore
          text={params.get('q') ?? ''}
          setText={(q) =>
            setParams((current) => {
              const next = new URLSearchParams(current)
              next.set('q', q)
              return next
            })
          }
          range={time.range}
          refetchInterval={time.refetchInterval}
          onZoom={(from, to) => time.setRange(absolute({ from, to }))}
        />
      ) : (
        <>
          <section className="card query-builder">
            <div className="query-row">
              <label className="field">
                <span className="field-label">Urządzenie</span>
                <select
                  value={deviceId}
                  onChange={(e) => {
                    setDeviceId(e.target.value)
                    setSensor('')
                  }}
                >
                  <option value="">— wybierz —</option>
                  {devices?.map((d) => (
                    <option key={d.id} value={d.id}>
                      {d.name}
                    </option>
                  ))}
                </select>
              </label>
              <label className="field">
                <span className="field-label">Czujnik</span>
                <select value={sensor} onChange={(e) => setSensor(e.target.value)}>
                  <option value="">— wybierz —</option>
                  {(device ? sensorsOfDevice : allSensors).map((s) => (
                    <option key={s.key} value={s.key}>
                      {s.label} ({s.unit})
                    </option>
                  ))}
                </select>
              </label>
              <button
                className="btn btn-primary"
                disabled={!deviceId || !sensor || selected.length >= MAX_SERIES || has({ deviceId, sensor })}
                onClick={() => add([{ deviceId, sensor }])}
              >
                <Icon name="plus" /> Dodaj serię
              </button>
              <button
                className="btn btn-ghost"
                disabled={!sensor || selected.length >= MAX_SERIES}
                title="Ten czujnik ze wszystkich urządzeń, które go mają"
                onClick={() =>
                  add(
                    (devices ?? [])
                      .filter((d) => findSensor(modes, d.mode, sensor))
                      .map((d) => ({ deviceId: d.id, sensor })),
                  )
                }
              >
                Dodaj ze wszystkich urządzeń
              </button>
            </div>
            {selected.length > 0 && (
              <div className="chips">
                {series.map((s, i) => (
                  <span key={s.panel.key} className="chip active">
                    <span className="swatch" style={{ background: s.panel.color }} />
                    {s.panel.label}
                    <button
                      className="chip-remove"
                      aria-label={`Usuń ${s.panel.label}`}
                      onClick={() => setSelected(selected.filter((_, j) => j !== i))}
                    >
                      <Icon name="x" />
                    </button>
                  </span>
                ))}
                <button className="btn btn-ghost btn-small" onClick={() => setSelected([])}>
                  Wyczyść
                </button>
              </div>
            )}
            {selected.length >= MAX_SERIES && (
              <p className="field-hint">Najwyżej {MAX_SERIES} serii naraz — usuń którąś, aby dodać kolejną.</p>
            )}
          </section>

          <ErrorBox error={error} />
          {selected.length === 0 ? (
            <div className="card empty">
              <p>Wybierz urządzenie i czujnik, aby zacząć.</p>
              <p className="small">
                Albo wybierz sam czujnik i kliknij „Dodaj ze wszystkich urządzeń”. Możesz też przejść tu z{' '}
                <Link to="/">widoku urządzenia</Link>.
              </p>
            </div>
          ) : first ? (
            <div className="panels">
              {[...groups].map(([unit, list]) => (
                <ChartPanel
                  key={unit}
                  title={[...new Set(list.map((s) => s.sensorLabel))].join(' · ')}
                  subtitle={unit}
                  unit={unit}
                  series={list.map((s) => s.panel)}
                  from={new Date(first.from).getTime()}
                  to={new Date(first.to).getTime()}
                  bucketSeconds={first.bucketSeconds}
                  storageKey={`enviromapper.explore.${unit}`}
                  onZoom={(from, to) => time.setRange(absolute({ from, to }))}
                  syncId="explore"
                  fetching={fetching}
                />
              ))}
            </div>
          ) : (
            !error && <p className="muted">Wczytywanie odczytów…</p>
          )}
        </>
      )}
    </>
  )
}

const pluralRules = new Intl.PluralRules('pl')
const plural = (n: number, one: string, few: string, many: string) =>
  `${n} ${{ one, few }[pluralRules.select(n) as 'one' | 'few'] ?? many}`

/** Series picked by a query (lib/ql): typed, run with Enter, kept in the URL as `q`. */
function QueryExplore({
  text,
  setText,
  range,
  refetchInterval,
  onZoom,
}: {
  text: string
  setText: (q: string) => void
  range: TimeRange
  refetchInterval: number | false
  onZoom: (from: number, to: number) => void
}) {
  const [draft, setDraft] = useState(text)
  const result = useQuerySeries(text, range, refetchInterval)
  const values = suggestionValues(result.subjects)
  const shown = result.series.slice(0, MAX_SERIES)
  const groups = new Map<string, typeof shown>()
  for (const s of shown) groups.set(s.unit, [...(groups.get(s.unit) ?? []), s])
  const w = result.window

  return (
    <>
      <section className="card query-builder">
        <QueryInput
          value={draft}
          onChange={setDraft}
          onRun={setText}
          error={draft === text ? result.queryError : null}
          values={values}
        />
        <p className="field-hint">
          {draft !== text
            ? 'Naciśnij Enter, aby uruchomić zapytanie.'
            : result.queryError
              ? null
              : `Pasujące urządzenia: ${result.matchedDevices}; ${plural(result.series.length, 'seria', 'serie', 'serii')} w wyniku.`}
          {result.truncated && ` Odczyty pobrano dla pierwszych ${MAX_QUERY_DEVICES} urządzeń; zawęź filtr.`}
          {result.series.length > MAX_SERIES &&
            ` Wykres pokazuje ${MAX_SERIES} pierwszych serii; dodaj np. „| top ${MAX_SERIES} by max” albo agregację.`}
        </p>
      </section>

      <ErrorBox error={result.error} />
      {!text.trim() && !result.queryError ? (
        <div className="card empty">
          <p>
            Wpisz zapytanie i naciśnij Enter, np. <code>sensor:temperature | avg by mode</code>.
          </p>
          <p className="small">Przycisk „?” w polu zapytania pokazuje składnię i przykłady.</p>
        </div>
      ) : result.queryError ? null : result.series.length === 0 && !result.loading ? (
        <div className="card empty">
          <p>Żaden czujnik nie pasuje do zapytania.</p>
        </div>
      ) : w ? (
        <div className="panels">
          {[...groups].map(([unit, list]) => (
            <ChartPanel
              key={unit}
              title={[...new Set(list.map((s) => s.sensorLabel))].join(' · ')}
              subtitle={unit}
              unit={unit}
              series={list.map((s) => ({
                key: s.key,
                label: s.label,
                color: `var(--series-${shown.indexOf(s) + 1})`,
                points: s.points.map((p) => ({ time: new Date(p.t).toISOString(), ...p })),
              }))}
              from={w.from}
              to={w.to}
              bucketSeconds={w.bucketSeconds}
              storageKey={`enviromapper.explore.q.${unit}`}
              onZoom={onZoom}
              syncId="explore"
              fetching={result.fetching}
            />
          ))}
        </div>
      ) : (
        !result.error && <p className="muted">Wczytywanie odczytów…</p>
      )}
    </>
  )
}
