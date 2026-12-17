import type { ModeInfo, SensorInfo } from '../api/types'

const dateTime = new Intl.DateTimeFormat('pl-PL', { dateStyle: 'short', timeStyle: 'medium' })
const time = new Intl.DateTimeFormat('pl-PL', { hour: '2-digit', minute: '2-digit' })
const dayTime = new Intl.DateTimeFormat('pl-PL', {
  day: '2-digit',
  month: '2-digit',
  hour: '2-digit',
  minute: '2-digit',
})

export const formatDateTime = (value: string | number | Date) => dateTime.format(new Date(value))
export const formatAxisTime = (value: number, spanMs: number) =>
  spanMs > 36 * 3600_000 ? dayTime.format(new Date(value)) : time.format(new Date(value))

export function formatValue(value: number, unit?: string) {
  const digits = Math.abs(value) >= 100 ? 0 : Math.abs(value) >= 10 ? 1 : 2
  const text = value.toLocaleString('pl-PL', { maximumFractionDigits: digits, minimumFractionDigits: digits })
  return unit ? `${text} ${unit}` : text
}

export function formatAgo(value: string | null) {
  if (!value) return 'brak danych'
  const seconds = Math.round((Date.now() - new Date(value).getTime()) / 1000)
  if (seconds < 60) return `${Math.max(seconds, 0)} s temu`
  if (seconds < 3600) return `${Math.round(seconds / 60)} min temu`
  if (seconds < 86400) return `${Math.round(seconds / 3600)} h temu`
  return formatDateTime(value)
}

/** A device counts as online when it reported within 3 simulator ticks (15 s each) plus slack. */
export const isOnline = (lastSeen: string | null) =>
  lastSeen !== null && Date.now() - new Date(lastSeen).getTime() < 60_000

export const findSensor = (modes: ModeInfo[] | undefined, mode: string, sensor: string): SensorInfo | undefined =>
  modes?.find((m) => m.key === mode)?.sensors.find((s) => s.key === sensor)

export const modeLabel = (modes: ModeInfo[] | undefined, mode: string) =>
  modes?.find((m) => m.key === mode)?.label ?? mode

const pluralRules = new Intl.PluralRules('pl')
/** "1 seria", "3 serie", "5 serii": the count with the Polish form that fits it. */
export const plural = (n: number, one: string, few: string, many: string) =>
  `${n.toLocaleString('pl')} ${{ one, few }[pluralRules.select(n) as 'one' | 'few'] ?? many}`
