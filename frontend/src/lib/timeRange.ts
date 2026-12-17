// Grafana-style time ranges kept in the URL: `from`/`to` are either relative ("now", "now-6h") or
// absolute epoch milliseconds. No imports, so `node --test` can run its test file directly.

export interface TimeRange {
  from: string
  to: string
}

export interface AbsoluteRange {
  from: number
  to: number
}

/** The API refuses longer ranges (DeviceEndpoints.MaxRange). */
export const MAX_RANGE_MS = 90 * 86_400_000

const UNIT_MS: Record<string, number> = { m: 60_000, h: 3_600_000, d: 86_400_000 }

export const quickRanges: (TimeRange & { label: string })[] = [
  { from: 'now-5m', to: 'now', label: 'Ostatnie 5 minut' },
  { from: 'now-15m', to: 'now', label: 'Ostatnie 15 minut' },
  { from: 'now-1h', to: 'now', label: 'Ostatnia godzina' },
  { from: 'now-3h', to: 'now', label: 'Ostatnie 3 godziny' },
  { from: 'now-6h', to: 'now', label: 'Ostatnie 6 godzin' },
  { from: 'now-12h', to: 'now', label: 'Ostatnie 12 godzin' },
  { from: 'now-24h', to: 'now', label: 'Ostatnie 24 godziny' },
  { from: 'now-2d', to: 'now', label: 'Ostatnie 2 dni' },
  { from: 'now-7d', to: 'now', label: 'Ostatnie 7 dni' },
  { from: 'now-30d', to: 'now', label: 'Ostatnie 30 dni' },
  { from: 'now-90d', to: 'now', label: 'Ostatnie 90 dni' },
]

export const refreshIntervals: { key: string; label: string; ms: number }[] = [
  { key: '', label: 'Wył.', ms: 0 },
  { key: '10s', label: '10 s', ms: 10_000 },
  { key: '30s', label: '30 s', ms: 30_000 },
  { key: '1m', label: '1 min', ms: 60_000 },
  { key: '5m', label: '5 min', ms: 300_000 },
  { key: '15m', label: '15 min', ms: 900_000 },
]

/** "now", "now-15m", "now-6h", "now-7d", epoch ms or an ISO date; null when it is none of them. */
export function resolveTime(raw: string, now: number): number | null {
  const value = raw.trim()
  if (value === 'now') return now
  const relative = /^now-(\d+)([mhd])$/.exec(value)
  if (relative) return now - Number(relative[1]) * UNIT_MS[relative[2]]
  if (/^\d+$/.test(value)) return Number(value)
  const parsed = Date.parse(value)
  return Number.isNaN(parsed) ? null : parsed
}

/** The absolute range, or null when an end does not parse or the range is empty or too long. */
export function resolveRange(range: TimeRange, now = Date.now()): AbsoluteRange | null {
  const from = resolveTime(range.from, now)
  const to = resolveTime(range.to, now)
  if (from === null || to === null || from >= to || to - from > MAX_RANGE_MS) return null
  return { from, to }
}

export const isRelative = (range: TimeRange) => range.to.trim() === 'now'

export const absolute = (range: AbsoluteRange): TimeRange => ({
  from: String(Math.round(range.from)),
  to: String(Math.round(range.to)),
})

/** How far past "now" a following window shows forecasts: half its span, within the API limit. */
export function aiWindow(range: TimeRange, r: AbsoluteRange): AbsoluteRange {
  if (!isRelative(range)) return r
  return { from: r.from, to: Math.min(r.to + (r.to - r.from) / 2, r.from + MAX_RANGE_MS) }
}

/** Moves the window by half its span back (-1) or forward (+1), never past now. */
export function shiftRange(range: AbsoluteRange, direction: -1 | 1, now = Date.now()): TimeRange {
  const span = range.to - range.from
  const to = Math.min(range.to + (direction * span) / 2, now)
  return absolute({ from: to - span, to })
}

/** Doubles the span around its centre (capped at the API limit), never past now. */
export function zoomOutRange(range: AbsoluteRange, now = Date.now()): TimeRange {
  const span = Math.min((range.to - range.from) * 2, MAX_RANGE_MS)
  const centre = (range.from + range.to) / 2
  const to = Math.min(centre + span / 2, now)
  return absolute({ from: to - span, to })
}
