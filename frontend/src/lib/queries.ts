import { useQuery } from '@tanstack/react-query'
import { api } from '../api/client'
import type { Alert, Device, ModeInfo } from '../api/types'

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
