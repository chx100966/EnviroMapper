import { useQuery } from '@tanstack/react-query'
import { api } from '../api/client'
import type { AiResultsResult, Alert, DashboardInfo, Device, ModeInfo, ReadingsResult } from '../api/types'
import { aiWindow, resolveRange, type TimeRange } from './timeRange'

export const useModes = () =>
  useQuery({ queryKey: ['modes'], queryFn: () => api<ModeInfo[]>('/meta/modes'), staleTime: Infinity })

export const useDevices = () =>
  useQuery({ queryKey: ['devices'], queryFn: () => api<Device[]>('/devices'), refetchInterval: 60_000 })

export const useAlerts = (status: string, deviceId?: string) =>
  useQuery({
    queryKey: ['alerts', status, deviceId ?? null],
    queryFn: () => {
      const query = new URLSearchParams({ status })
      if (deviceId) query.set('deviceId', deviceId)
      return api<Alert[]>(`/alerts?${query}`)
    },
  })

/**
 * Query options for one device's readings over a (possibly relative) range: "now" is resolved at
 * fetch time, so a refetch moves the window. The previous data stays on screen while it reloads.
 */
export const readingsQuery = (deviceId: string, range: TimeRange, refetchInterval: number | false = false) => ({
  queryKey: ['readings', deviceId, range.from, range.to],
  queryFn: () => {
    const r = resolveRange(range)
    if (!r) throw new Error('Nieprawidłowy zakres czasu: początek musi być przed końcem, najwyżej 90 dni.')
    const query = new URLSearchParams({ from: new Date(r.from).toISOString(), to: new Date(r.to).toISOString() })
    return api<ReadingsResult>(`/devices/${encodeURIComponent(deviceId)}/readings?${query}`)
  },
  refetchInterval,
  // Only the same device's previous data: never show one device's numbers under another's name.
  placeholderData: (previous: ReadingsResult | undefined, query?: { queryKey: readonly unknown[] }) =>
    query?.queryKey[1] === deviceId ? previous : undefined,
})

/**
 * AI results (anomalies, forecasts) of one device. A window that follows "now" reaches half its
 * span into the future, so forecasts show next to the readings.
 */
export const aiQuery = (deviceId: string, range: TimeRange, refetchInterval: number | false = false) => ({
  queryKey: ['ai', deviceId, range.from, range.to],
  queryFn: () => {
    const r = resolveRange(range)
    if (!r) throw new Error('Nieprawidłowy zakres czasu.')
    const w = aiWindow(range, r)
    const query = new URLSearchParams({ from: new Date(w.from).toISOString(), to: new Date(w.to).toISOString() })
    return api<AiResultsResult>(`/devices/${encodeURIComponent(deviceId)}/ai?${query}`)
  },
  refetchInterval,
  placeholderData: (previous: AiResultsResult | undefined, query?: { queryKey: readonly unknown[] }) =>
    query?.queryKey[1] === deviceId ? previous : undefined,
})

export const dashboardsQuery = {
  queryKey: ['dashboards'],
  queryFn: () => api<DashboardInfo[]>('/dashboards'),
}

export const dashboardQuery = (id: string) => ({
  queryKey: ['dashboards', id],
  queryFn: () => api<DashboardInfo>(`/dashboards/${encodeURIComponent(id)}`),
})
