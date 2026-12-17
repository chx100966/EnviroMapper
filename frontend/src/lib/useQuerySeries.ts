import { useMemo } from 'react'
import { useQueries } from '@tanstack/react-query'
import type { Device, ModeInfo } from '../api/types'
import { applyStages, parseQuery, QueryError, selectSubjects, type ResultSeries, type Subject } from './ql'
import { readingsQuery, useDevices, useModes } from './queries'
import type { TimeRange } from './timeRange'

/** Devices one query may read at once (one request each). */
export const MAX_QUERY_DEVICES = 25

/** Every sensor of every device, as the query language sees it. */
export function subjectsOf(devices: Device[] | undefined, modes: ModeInfo[] | undefined): Subject[] {
  return (devices ?? []).flatMap((d) => {
    const mode = modes?.find((m) => m.key === d.mode)
    return (mode?.sensors ?? []).map((s) => ({
      device: d.id,
      name: d.name,
      mode: d.mode,
      modeLabel: mode?.label ?? d.mode,
      sensor: s.key,
      sensorLabel: s.label,
      unit: s.unit,
      location: d.location ?? '',
    }))
  })
}

/** Values the editor suggests after "field:". */
export function suggestionValues(subjects: Subject[]) {
  const uniq = (xs: string[]) => [...new Set(xs.filter(Boolean))].sort((a, b) => a.localeCompare(b, 'pl'))
  return {
    device: uniq(subjects.map((s) => s.device)),
    name: uniq(subjects.map((s) => s.name)),
    mode: uniq(subjects.map((s) => s.mode)),
    sensor: uniq(subjects.map((s) => s.sensor)),
    location: uniq(subjects.map((s) => s.location)),
  }
}

/**
 * Runs a query over a time range: parses it, picks the matching sensors, reads their devices and
 * applies the stages. Errors in the query come back as `queryError` (with the position).
 */
export function useQuerySeries(text: string, range: TimeRange, refetchInterval: number | false = false) {
  const { data: devices } = useDevices()
  const { data: modes } = useModes()
  const subjects = useMemo(() => subjectsOf(devices, modes), [devices, modes])

  const parsed = useMemo(() => {
    try {
      return { query: parseQuery(text), error: null }
    } catch (e) {
      if (e instanceof QueryError) return { query: null, error: e }
      throw e
    }
  }, [text])

  const selected = useMemo(() => (parsed.query ? selectSubjects(parsed.query, subjects) : []), [parsed.query, subjects])
  const allDeviceIds = [...new Set(selected.map((s) => s.device))]
  const deviceIds = allDeviceIds.slice(0, MAX_QUERY_DEVICES)
  const results = useQueries({ queries: deviceIds.map((id) => readingsQuery(id, range, refetchInterval)) })

  const byDevice = new Map(deviceIds.map((id, i) => [id, results[i]?.data]))
  const first = results.find((r) => r.data)?.data
  const series: ResultSeries[] = parsed.query
    ? applyStages(
        parsed.query.stages,
        selected
          .filter((s) => byDevice.has(s.device))
          .map((s) => ({
            subject: s,
            points: (byDevice.get(s.device)?.series.find((x) => x.sensor === s.sensor)?.points ?? []).map((p) => ({
              t: new Date(p.time).getTime(),
              avg: p.avg,
              min: p.min,
              max: p.max,
            })),
          })),
      )
    : []

  return {
    subjects,
    queryError: parsed.error,
    series,
    /** How many devices matched, and whether some were left out (MAX_QUERY_DEVICES). */
    matchedDevices: allDeviceIds.length,
    truncated: allDeviceIds.length > deviceIds.length,
    loading: deviceIds.length > 0 && !first,
    fetching: results.some((r) => r.isFetching),
    error: results.find((r) => r.error)?.error ?? null,
    window: first
      ? { from: new Date(first.from).getTime(), to: new Date(first.to).getTime(), bucketSeconds: first.bucketSeconds }
      : null,
  }
}
