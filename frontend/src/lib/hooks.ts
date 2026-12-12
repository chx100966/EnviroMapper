import { useCallback, useEffect, useState } from 'react'
import { useSearchParams } from 'react-router'
import { isRelative, refreshIntervals, type TimeRange } from './timeRange'

/** useState persisted in localStorage (per browser): panel options, filters, theme. */
export function useStoredState<T>(key: string, initial: T) {
  const [value, setValue] = useState<T>(() => {
    try {
      const stored = localStorage.getItem(key)
      return stored === null ? initial : { ...initial, ...JSON.parse(stored) }
    } catch {
      return initial
    }
  })
  useEffect(() => localStorage.setItem(key, JSON.stringify(value)), [key, value])
  return [value, setValue] as const
}

/** Simple values (strings) persisted the same way, without the object merge. */
export function useStoredString<T extends string>(key: string, initial: T) {
  const [value, setValue] = useState<T>(() => (localStorage.getItem(key) as T | null) ?? initial)
  useEffect(() => localStorage.setItem(key, value), [key, value])
  return [value, setValue] as const
}

/**
 * The page's time range and auto-refresh, kept in the URL (?from=now-6h&to=now&refresh=30s) so a
 * view can be bookmarked and shared, like in Grafana. Other search params are left alone.
 */
export function useTimeRange(defaultFrom = 'now-1h') {
  const [params, setParams] = useSearchParams()
  const range: TimeRange = { from: params.get('from') ?? defaultFrom, to: params.get('to') ?? 'now' }
  const refreshKey = params.get('refresh') ?? ''
  const refresh = refreshIntervals.find((r) => r.key === refreshKey) ?? refreshIntervals[0]

  const update = useCallback(
    (changes: Record<string, string>) =>
      setParams(
        (current) => {
          const next = new URLSearchParams(current)
          for (const [k, v] of Object.entries(changes)) {
            if (v) next.set(k, v)
            else next.delete(k)
          }
          return next
        },
        { replace: false },
      ),
    [setParams],
  )

  return {
    range,
    setRange: (r: TimeRange) => update({ from: r.from, to: r.to }),
    refresh,
    setRefresh: (key: string) => update({ refresh: key }),
    /** Auto refresh only makes sense when the window follows "now". */
    refetchInterval: isRelative(range) && refresh.ms > 0 ? refresh.ms : (false as const),
  }
}

export type Theme = 'system' | 'light' | 'dark'

/** Applies the chosen theme as data-theme on <html>; "system" follows the OS setting. */
export function useTheme() {
  const [theme, setTheme] = useStoredString<Theme>('enviromapper.theme', 'system')
  useEffect(() => {
    if (theme === 'system') document.documentElement.removeAttribute('data-theme')
    else document.documentElement.setAttribute('data-theme', theme)
  }, [theme])
  return [theme, setTheme] as const
}
