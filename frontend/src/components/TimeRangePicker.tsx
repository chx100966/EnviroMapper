import { useState } from 'react'
import { useIsFetching, useQueryClient } from '@tanstack/react-query'
import { formatDateTime } from '../lib/format'
import type { useTimeRange } from '../lib/hooks'
import {
  quickRanges,
  refreshIntervals,
  resolveRange,
  resolveTime,
  shiftRange,
  zoomOutRange,
  type TimeRange,
} from '../lib/timeRange'
import { Icon } from './Icon'

type Props = ReturnType<typeof useTimeRange>

const pad = (n: number) => String(n).padStart(2, '0')
/** Absolute times are edited as "YYYY-MM-DD HH:mm:ss" in local time; relative ones stay as typed. */
function toInput(raw: string) {
  if (raw.startsWith('now')) return raw
  const t = resolveTime(raw, Date.now())
  if (t === null) return raw
  const d = new Date(t)
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())} ${pad(d.getHours())}:${pad(d.getMinutes())}:${pad(d.getSeconds())}`
}
// "2026-01-10 12:00" -> "2026-01-10T12:00": the ISO form without offset parses as local time everywhere.
const fromInput = (value: string) => {
  const v = value.trim()
  if (v.startsWith('now')) return v
  const t = resolveTime(v.replace(' ', 'T'), Date.now())
  return t === null ? v : String(t)
}

function rangeLabel(range: TimeRange) {
  const quick = quickRanges.find((q) => q.from === range.from && q.to === range.to)
  if (quick) return quick.label
  if (range.from.startsWith('now') || range.to.startsWith('now')) return `${range.from} → ${range.to}`
  const r = resolveRange(range)
  return r ? `${formatDateTime(r.from)} → ${formatDateTime(r.to)}` : 'Nieprawidłowy zakres'
}

export function TimeRangePicker({ range, setRange, refresh, setRefresh }: Props) {
  const queryClient = useQueryClient()
  const fetching = useIsFetching({ queryKey: ['readings'] }) > 0
  const [open, setOpen] = useState(false)
  const [draft, setDraft] = useState({ from: '', to: '' })
  const [error, setError] = useState('')
  const absolute = resolveRange(range)

  const openMenu = () => {
    setDraft({ from: toInput(range.from), to: toInput(range.to) })
    setError('')
    setOpen(true)
  }
  const choose = (r: TimeRange) => {
    setRange(r)
    setOpen(false)
  }
  const apply = () => {
    const next = { from: fromInput(draft.from), to: fromInput(draft.to) }
    if (!resolveRange(next)) {
      setError('Podaj poprawny zakres: początek przed końcem, najwyżej 90 dni.')
      return
    }
    choose(next)
  }

  return (
    <div className="time-picker">
      <div className="btn-group">
        <button
          className="btn btn-ghost btn-icon"
          title="Przesuń wstecz"
          aria-label="Przesuń zakres wstecz"
          disabled={!absolute}
          onClick={() => absolute && setRange(shiftRange(absolute, -1))}
        >
          <Icon name="chevron-left" />
        </button>
        <button className="btn btn-ghost time-picker-trigger" onClick={openMenu} aria-expanded={open}>
          <Icon name="clock" />
          <span>{rangeLabel(range)}</span>
          <Icon name="chevron-down" />
        </button>
        <button
          className="btn btn-ghost btn-icon"
          title="Przesuń do przodu"
          aria-label="Przesuń zakres do przodu"
          disabled={!absolute || range.to === 'now'}
          onClick={() => absolute && setRange(shiftRange(absolute, 1))}
        >
          <Icon name="chevron-right" />
        </button>
      </div>
      <button
        className="btn btn-ghost btn-icon"
        title="Oddal (2× dłuższy zakres)"
        aria-label="Oddal"
        disabled={!absolute}
        onClick={() => absolute && setRange(zoomOutRange(absolute))}
      >
        <Icon name="zoom-out" />
      </button>
      <div className="btn-group">
        <button
          className="btn btn-ghost btn-icon"
          title="Odśwież teraz"
          aria-label="Odśwież teraz"
          onClick={() => queryClient.invalidateQueries({ queryKey: ['readings'] })}
        >
          <Icon name="refresh" className={fetching ? 'spin' : undefined} />
        </button>
        <select
          className="refresh-select"
          aria-label="Automatyczne odświeżanie"
          title={range.to === 'now' ? 'Automatyczne odświeżanie' : 'Działa tylko dla zakresu kończącego się na „now”'}
          value={refresh.key}
          onChange={(e) => setRefresh(e.target.value)}
        >
          {refreshIntervals.map((r) => (
            <option key={r.key} value={r.key}>
              {r.key ? `↻ ${r.label}` : 'Auto: wył.'}
            </option>
          ))}
        </select>
      </div>

      {open && (
        <>
          <div className="backdrop" onClick={() => setOpen(false)} />
          <div
            className="dropdown time-menu"
            role="dialog"
            aria-label="Zakres czasu"
            onKeyDown={(e) => e.key === 'Escape' && setOpen(false)}
          >
            <form
              className="time-menu-custom"
              onSubmit={(e) => {
                e.preventDefault()
                apply()
              }}
            >
              <h4>Zakres własny</h4>
              <label className="field">
                <span className="field-label">Od</span>
                <input value={draft.from} onChange={(e) => setDraft({ ...draft, from: e.target.value })} autoFocus />
              </label>
              <label className="field">
                <span className="field-label">Do</span>
                <input value={draft.to} onChange={(e) => setDraft({ ...draft, to: e.target.value })} />
              </label>
              <p className="field-hint">
                Data <code>2026-01-10 08:00</code> albo wyrażenie <code>now</code>, <code>now-30m</code>,{' '}
                <code>now-12h</code>, <code>now-3d</code>. Zaznacz fragment wykresu myszą, aby go przybliżyć.
              </p>
              {error && <span className="field-error">{error}</span>}
              <button className="btn btn-primary" type="submit">
                Zastosuj
              </button>
            </form>
            <ul className="time-menu-quick">
              {quickRanges.map((q) => {
                const active = q.from === range.from && q.to === range.to
                return (
                  <li key={q.from}>
                    <button className={active ? 'active' : ''} onClick={() => choose(q)}>
                      {q.label}
                      {active && <Icon name="check" />}
                    </button>
                  </li>
                )
              })}
            </ul>
          </div>
        </>
      )}
    </div>
  )
}
