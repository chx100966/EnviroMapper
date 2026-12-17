// Dashboard panels as stored in the definition JSON on the server (GET /dashboards/{id}). The JSON
// may come from an older version of the app or be edited by hand, so it is read defensively.

export type PanelType = 'timeseries' | 'stat' | 'table' | 'alerts'
export type PanelStat = 'last' | 'avg' | 'min' | 'max'

export interface Panel {
  id: string
  type: PanelType
  title: string
  /** A query in the lib/ql language; for alerts it picks the devices. */
  query: string
  /** 1: half the row, 2: the whole row. */
  width: 1 | 2
  /** What a stat panel shows. */
  stat: PanelStat
}

export const PANEL_TYPES: { key: PanelType; label: string }[] = [
  { key: 'timeseries', label: 'Wykres' },
  { key: 'stat', label: 'Wartość' },
  { key: 'table', label: 'Tabela' },
  { key: 'alerts', label: 'Alerty' },
]

export const PANEL_STATS: { key: PanelStat; label: string }[] = [
  { key: 'last', label: 'Ostatnia' },
  { key: 'avg', label: 'Średnia' },
  { key: 'min', label: 'Minimum' },
  { key: 'max', label: 'Maksimum' },
]

const types = PANEL_TYPES.map((t) => t.key) as string[]
const stats = PANEL_STATS.map((s) => s.key) as string[]

export const newPanelId = () => Math.random().toString(36).slice(2, 10)

export const newPanel = (type: PanelType = 'timeseries'): Panel => ({
  id: newPanelId(),
  type,
  title: '',
  query: '',
  width: 1,
  stat: 'last',
})

/** The valid panels of a definition; unknown panel types are dropped, missing fields filled in. */
export function panelsOf(definition: unknown): Panel[] {
  const list = (definition as { panels?: unknown } | null)?.panels
  if (!Array.isArray(list)) return []
  return list.flatMap((raw): Panel[] => {
    if (typeof raw !== 'object' || raw === null) return []
    const p = raw as Record<string, unknown>
    if (typeof p.type !== 'string' || !types.includes(p.type)) return []
    return [
      {
        id: typeof p.id === 'string' && p.id ? p.id : newPanelId(),
        type: p.type as PanelType,
        title: typeof p.title === 'string' ? p.title : '',
        query: typeof p.query === 'string' ? p.query : '',
        width: p.width === 2 ? 2 : 1,
        stat: typeof p.stat === 'string' && stats.includes(p.stat) ? (p.stat as PanelStat) : 'last',
      },
    ]
  })
}

/** The list with panel i moved one place back (-1) or forward (+1); the same list at an edge. */
export function movePanel<T>(list: T[], i: number, direction: -1 | 1): T[] {
  const j = i + direction
  if (j < 0 || j >= list.length) return list
  const next = [...list]
  ;[next[i], next[j]] = [next[j], next[i]]
  return next
}

/** Panels a new dashboard starts with when made from the example: one of each kind. */
export const examplePanels = (): Panel[] => [
  { ...newPanel('stat'), title: 'Najwyższe drgania', query: 'sensor:vibration | max', stat: 'last' },
  { ...newPanel('stat'), title: 'Temperatura (średnio w trybach)', query: 'sensor:temperature | avg by mode' },
  { ...newPanel('timeseries'), title: 'Temperatura w trybach', query: 'sensor:temperature | avg by mode', width: 2 },
  { ...newPanel('table'), title: 'Wilgotność gleby', query: 'sensor:soil_moisture' },
  { ...newPanel('alerts'), title: 'Aktywne alerty', query: '' },
]
