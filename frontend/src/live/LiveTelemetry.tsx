import { createContext, useContext, useEffect, useRef, useState, type ReactNode } from 'react'
import { HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr'
import { useQueryClient } from '@tanstack/react-query'
import { tokenStore } from '../api/client'
import type { LiveReading } from '../api/types'

type Listener = (reading: LiveReading) => void
export type LiveStatus = 'connecting' | 'live' | 'offline'

interface LiveState {
  status: LiveStatus
  /** Last live message per device, for the latest-value tiles. */
  latest: Record<string, LiveReading>
  subscribe: (listener: Listener) => () => void
}

const LiveContext = createContext<LiveState | null>(null)

/**
 * One SignalR connection to /api/hubs/telemetry for the signed-in user. Live readings update the
 * tiles and charts; alert changes refresh the alert and device queries.
 */
export function LiveTelemetryProvider({ children }: { children: ReactNode }) {
  const queryClient = useQueryClient()
  const [status, setStatus] = useState<LiveStatus>('connecting')
  const [latest, setLatest] = useState<Record<string, LiveReading>>({})
  const listeners = useRef(new Set<Listener>())

  useEffect(() => {
    const connection = new HubConnectionBuilder()
      .withUrl('/api/hubs/telemetry', { accessTokenFactory: () => tokenStore.get() ?? '' })
      .withAutomaticReconnect([0, 2000, 5000, 10000, 30000])
      .configureLogging(LogLevel.Warning)
      .build()

    connection.on('reading', (reading: LiveReading) => {
      setLatest((current) => ({ ...current, [reading.deviceId]: reading }))
      listeners.current.forEach((listener) => listener(reading))
    })
    connection.on('alert', () => {
      queryClient.invalidateQueries({ queryKey: ['alerts'] })
      queryClient.invalidateQueries({ queryKey: ['devices'] })
    })
    connection.onreconnecting(() => setStatus('connecting'))
    connection.onreconnected(() => setStatus('live'))
    connection.onclose(() => setStatus('offline'))

    let stopped = false
    const start = async () => {
      try {
        await connection.start()
        if (!stopped) setStatus('live')
      } catch {
        if (stopped) return
        setStatus('offline')
        setTimeout(() => {
          if (!stopped && connection.state === HubConnectionState.Disconnected) start()
        }, 10000)
      }
    }
    start()
    return () => {
      stopped = true
      connection.stop()
    }
  }, [queryClient])

  const subscribe = (listener: Listener) => {
    listeners.current.add(listener)
    return () => {
      listeners.current.delete(listener)
    }
  }

  return <LiveContext.Provider value={{ status, latest, subscribe }}>{children}</LiveContext.Provider>
}

// eslint-disable-next-line react-refresh/only-export-components
export function useLive() {
  const context = useContext(LiveContext)
  if (!context) throw new Error('useLive outside LiveTelemetryProvider')
  return context
}
