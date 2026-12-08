import { useState } from 'react'
import {
  Area,
  CartesianGrid,
  ComposedChart,
  Line,
  ReferenceLine,
  ResponsiveContainer,
  Tooltip,
  XAxis,
  YAxis,
} from 'recharts'
import type { SensorInfo, SeriesPoint, Threshold } from '../api/types'
import { formatAxisTime, formatDateTime, formatValue } from '../lib/format'

interface Props {
  sensor: SensorInfo
  points: SeriesPoint[]
  threshold?: Threshold
  from: number
  to: number
  bucketSeconds: number
}

interface Row {
  t: number
  avg: number
  band: [number, number]
}

/**
 * One sensor of one device over time: the bucket average as a 2px line, the bucket min-max as a
 * faint band, alarm thresholds as labelled reference lines. One series per chart (small multiples
 * per sensor), so no legend - the title names it. A table view carries the same numbers.
 */
export function SensorChart({ sensor, points, threshold, from, to, bucketSeconds }: Props) {
  const [table, setTable] = useState(false)
  const rows: Row[] = points.map((p) => ({ t: new Date(p.time).getTime(), avg: p.avg, band: [p.min, p.max] }))
  const span = to - from
  const last = points.at(-1)
  // Label above the line for the lower limit (clear of the x-axis), below it for the upper one.
  const limits = threshold?.enabled
    ? [
        ...(threshold.max !== null ? [{ value: threshold.max, position: 'insideTopRight' as const }] : []),
        ...(threshold.min !== null ? [{ value: threshold.min, position: 'insideBottomRight' as const }] : []),
      ]
    : []
  const axisNumber = (v: number) => v.toLocaleString('pl-PL', { maximumFractionDigits: 2 })

  return (
    <section className="card chart-card">
      <header className="chart-head">
        <div>
          <h3>{sensor.label}</h3>
          <p className="muted">
            {sensor.unit} ·{' '}
            {bucketSeconds >= 60 ? `średnia z ${bucketSeconds / 60} min` : `średnia z ${bucketSeconds} s`}
          </p>
        </div>
        <div className="chart-head-right">
          {last && <span className="chart-last">{formatValue(last.avg, sensor.unit)}</span>}
          <button className="btn btn-ghost btn-small" onClick={() => setTable(!table)}>
            {table ? 'Wykres' : 'Tabela'}
          </button>
        </div>
      </header>

      {rows.length === 0 ? (
        <p className="empty">Brak odczytów w wybranym zakresie.</p>
      ) : table ? (
        <div className="table-scroll">
          <table className="table">
            <thead>
              <tr>
                <th>Czas</th>
                <th className="num">Średnia</th>
                <th className="num">Min</th>
                <th className="num">Max</th>
              </tr>
            </thead>
            <tbody>
              {[...points].reverse().map((p) => (
                <tr key={p.time}>
                  <td>{formatDateTime(p.time)}</td>
                  <td className="num">{formatValue(p.avg)}</td>
                  <td className="num">{formatValue(p.min)}</td>
                  <td className="num">{formatValue(p.max)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ) : (
        <ResponsiveContainer width="100%" height={220}>
          <ComposedChart data={rows} margin={{ top: 8, right: 12, bottom: 0, left: 0 }}>
            <CartesianGrid vertical={false} stroke="var(--grid)" />
            <XAxis
              dataKey="t"
              type="number"
              scale="time"
              domain={[from, to]}
              tickFormatter={(v: number) => formatAxisTime(v, span)}
              stroke="var(--axis)"
              tick={{ fill: 'var(--text-secondary)', fontSize: 12 }}
              minTickGap={40}
            />
            <YAxis
              width={48}
              domain={['auto', 'auto']}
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
                    <div>
                      <strong>{formatValue(row.avg, sensor.unit)}</strong> średnio
                    </div>
                    <div className="muted">
                      min {formatValue(row.band[0])} · max {formatValue(row.band[1])}
                    </div>
                  </div>
                )
              }}
            />
            <Area dataKey="band" stroke="none" fill="var(--series-1)" fillOpacity={0.1} isAnimationActive={false} />
            <Line
              dataKey="avg"
              stroke="var(--series-1)"
              strokeWidth={2}
              dot={false}
              activeDot={{ r: 4, stroke: 'var(--surface-1)', strokeWidth: 2 }}
              isAnimationActive={false}
            />
            {limits.map((limit) => (
              <ReferenceLine
                key={limit.position}
                y={limit.value}
                stroke="var(--status-critical)"
                strokeWidth={1}
                ifOverflow="extendDomain"
                label={{
                  value: `próg ${axisNumber(limit.value)}`,
                  position: limit.position,
                  fill: 'var(--text-secondary)',
                  fontSize: 11,
                }}
              />
            ))}
          </ComposedChart>
        </ResponsiveContainer>
      )}
    </section>
  )
}
