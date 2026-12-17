// A small KQL-like query language for picking telemetry series, as in OpenSearch Dashboards or
// Grafana. Pure functions without React, so `node --test` runs ql.test.ts directly.
//
//   mode:industry and sensor:(vibration or temperature) and not device:sim-* | avg by mode | top 5 by max
//
// Filter: field:value terms (device, name, mode, sensor, location, or their Polish names), `*`
// wildcards, "quoted values", and/or/not, parentheses; adjacent terms mean "and"; a bare word looks
// in name, id and location. Stages after `|`: avg|min|max|sum|count [by field], top N [by stat],
// limit N.

import { fold } from './search.ts'

export type Field = 'device' | 'name' | 'mode' | 'sensor' | 'location'
export type AggFn = 'avg' | 'min' | 'max' | 'sum' | 'count'
export type Stat = 'last' | 'avg' | 'min' | 'max'

export type Expr =
  | { type: 'and' | 'or'; left: Expr; right: Expr }
  | { type: 'not'; expr: Expr }
  | { type: 'term'; field: Field | null; values: string[] }

export type Stage =
  { kind: 'agg'; fn: AggFn; by: Field | null } | { kind: 'top'; n: number; by: Stat } | { kind: 'limit'; n: number }

export interface Query {
  filter: Expr | null
  stages: Stage[]
}

/** One sensor of one device: what a query filters. */
export interface Subject {
  device: string
  name: string
  mode: string
  modeLabel: string
  sensor: string
  sensorLabel: string
  unit: string
  location: string
}

export class QueryError extends Error {
  readonly pos: number
  constructor(message: string, pos: number) {
    super(message)
    this.pos = pos
  }
}

const FIELD_NAMES: Record<Field, string[]> = {
  device: ['device', 'urzadzenie', 'id'],
  name: ['name', 'nazwa'],
  mode: ['mode', 'tryb'],
  sensor: ['sensor', 'czujnik'],
  location: ['location', 'lokalizacja', 'miejsce'],
}
export const FIELDS = Object.keys(FIELD_NAMES) as Field[]
const AGG_FNS: AggFn[] = ['avg', 'min', 'max', 'sum', 'count']
const STATS: Stat[] = ['last', 'avg', 'min', 'max']
const STAGES = [...AGG_FNS, 'top', 'limit']

const fieldOf = (word: string): Field | undefined => FIELDS.find((f) => FIELD_NAMES[f].includes(fold(word)))

// --- tokens -------------------------------------------------------------------------------------

type Token = { kind: '(' | ')' | ':' | '|'; pos: number } | { kind: 'word' | 'string'; value: string; pos: number }

function tokenize(text: string): Token[] {
  const tokens: Token[] = []
  let i = 0
  while (i < text.length) {
    const c = text[i]
    if (/\s/.test(c)) {
      i++
    } else if (c === '(' || c === ')' || c === ':' || c === '|') {
      tokens.push({ kind: c, pos: i })
      i++
    } else if (c === '"') {
      const end = text.indexOf('"', i + 1)
      if (end < 0) throw new QueryError('Brak zamykającego cudzysłowu.', i)
      tokens.push({ kind: 'string', value: text.slice(i + 1, end), pos: i })
      i = end + 1
    } else {
      const start = i
      while (i < text.length && !/[\s():|"]/.test(text[i])) i++
      tokens.push({ kind: 'word', value: text.slice(start, i), pos: start })
    }
  }
  return tokens
}

const isKeyword = (t: Token | undefined, keyword: string) => t?.kind === 'word' && t.value.toLowerCase() === keyword

// --- parser -------------------------------------------------------------------------------------

/** Parses a query; throws QueryError with the position of the problem. */
export function parseQuery(text: string): Query {
  const tokens = tokenize(text)
  let i = 0
  const end = text.length
  const peek = () => tokens[i]
  const posOf = (t: Token | undefined) => t?.pos ?? end

  function parseOr(): Expr {
    let left = parseAnd()
    while (isKeyword(peek(), 'or')) {
      i++
      left = { type: 'or', left, right: parseAnd() }
    }
    return left
  }

  function parseAnd(): Expr {
    let left = parseUnary()
    for (;;) {
      const t = peek()
      if (!t || t.kind === ')' || t.kind === '|' || isKeyword(t, 'or')) return left
      if (isKeyword(t, 'and')) i++
      left = { type: 'and', left, right: parseUnary() }
    }
  }

  function parseUnary(): Expr {
    if (isKeyword(peek(), 'not')) {
      i++
      return { type: 'not', expr: parseUnary() }
    }
    return parsePrimary()
  }

  function parsePrimary(): Expr {
    const t = peek()
    if (!t || t.kind === '|' || t.kind === ')' || isKeyword(t, 'and') || isKeyword(t, 'or')) {
      throw new QueryError('Brak warunku: wpisz np. mode:industry albo nazwę urządzenia.', posOf(t))
    }
    if (t.kind === '(') {
      i++
      const inner = parseOr()
      if (peek()?.kind !== ')') throw new QueryError('Brak „)” zamykającego nawias.', posOf(peek()))
      i++
      return inner
    }
    if (t.kind !== 'word' && t.kind !== 'string') throw new QueryError('Przed „:” brakuje nazwy pola.', t.pos)
    i++
    const value = t.value
    if (t.kind === 'word' && peek()?.kind === ':') {
      const field = fieldOf(value)
      if (!field) {
        throw new QueryError(`Nieznane pole „${value}”. Dostępne: ${FIELDS.join(', ')}.`, t.pos)
      }
      const colon = tokens[i++]
      return { type: 'term', field, values: parseValues(colon.pos + 1, value) }
    }
    return { type: 'term', field: null, values: [value] }
  }

  function parseValues(after: number, field: string): string[] {
    const t = peek()
    if (t?.kind === 'word' || t?.kind === 'string') {
      i++
      return [t.value]
    }
    if (t?.kind === '(') {
      i++
      const values: string[] = []
      for (;;) {
        const v = peek()
        if (v?.kind !== 'word' && v?.kind !== 'string') {
          throw new QueryError(`Brak wartości w liście „${field}:(…)”.`, posOf(v))
        }
        i++
        values.push(v.value)
        if (isKeyword(peek(), 'or')) {
          i++
          continue
        }
        if (peek()?.kind !== ')') throw new QueryError('Brak „)” zamykającego listę wartości.', posOf(peek()))
        i++
        return values
      }
    }
    throw new QueryError(`Brak wartości po „${field}:”.`, after)
  }

  function parseNumber(): number {
    const t = peek()
    const n = t?.kind === 'word' ? Number(t.value) : NaN
    if (!Number.isInteger(n) || n < 1) throw new QueryError('Tu potrzebna jest liczba całkowita, np. 5.', posOf(t))
    i++
    return n
  }

  function parseStage(): Stage {
    const t = peek()
    if (t?.kind !== 'word') throw new QueryError(`Brak etapu po „|”. Dostępne: ${STAGES.join(', ')}.`, posOf(t))
    i++
    const name = t.value.toLowerCase()
    let stage: Stage
    if ((AGG_FNS as string[]).includes(name)) {
      let by: Field | null = null
      if (isKeyword(peek(), 'by')) {
        i++
        const f = peek()
        by = f?.kind === 'word' ? (fieldOf(f.value) ?? null) : null
        if (!by) throw new QueryError(`Po „by” podaj pole: ${FIELDS.join(', ')}.`, posOf(f))
        i++
      }
      stage = { kind: 'agg', fn: name as AggFn, by }
    } else if (name === 'top') {
      const n = parseNumber()
      let by: Stat = 'avg'
      if (isKeyword(peek(), 'by')) {
        i++
        const s = peek()
        if (s?.kind !== 'word' || !(STATS as string[]).includes(s.value.toLowerCase())) {
          throw new QueryError(`Po „top N by” podaj: ${STATS.join(', ')}.`, posOf(s))
        }
        i++
        by = s.value.toLowerCase() as Stat
      }
      stage = { kind: 'top', n, by }
    } else if (name === 'limit') {
      stage = { kind: 'limit', n: parseNumber() }
    } else {
      throw new QueryError(`Nieznany etap „${t.value}”. Dostępne: ${STAGES.join(', ')}.`, t.pos)
    }
    if (peek() && peek()!.kind !== '|') throw new QueryError('Nadmiarowy tekst w etapie.', posOf(peek()))
    return stage
  }

  let filter: Expr | null = null
  if (peek() && peek()!.kind !== '|') {
    filter = parseOr()
    if (peek()?.kind === ')') throw new QueryError('Nadmiarowy „)”.', posOf(peek()))
  }
  const stages: Stage[] = []
  while (peek()?.kind === '|') {
    i++
    stages.push(parseStage())
  }
  return { filter, stages }
}

// --- matching -----------------------------------------------------------------------------------

function valueMatches(pattern: string, candidates: string[], prefix: boolean): boolean {
  const p = fold(pattern)
  if (p.includes('*')) {
    const re = new RegExp(
      `^${p
        .split('*')
        .map((x) => x.replace(/[.+?^${}()|[\]\\]/g, '\\$&'))
        .join('.*')}$`,
    )
    return candidates.some((c) => re.test(fold(c)))
  }
  return candidates.some((c) => fold(c) === p || (prefix && fold(c).startsWith(p)))
}

/** Whether a subject passes the filter (null = everything). */
export function matches(expr: Expr | null, s: Subject): boolean {
  if (!expr) return true
  switch (expr.type) {
    case 'and':
      return matches(expr.left, s) && matches(expr.right, s)
    case 'or':
      return matches(expr.left, s) || matches(expr.right, s)
    case 'not':
      return !matches(expr.expr, s)
    case 'term': {
      const { field, values } = expr
      if (field === null) {
        const text = fold(`${s.name} ${s.device} ${s.location}`)
        return values.some((v) => text.includes(fold(v).replaceAll('*', '')))
      }
      // Modes and sensors also match their labels, from the start ("przemysl" finds "Przemysł / UR").
      const candidates =
        field === 'mode' ? [s.mode, s.modeLabel] : field === 'sensor' ? [s.sensor, s.sensorLabel] : [s[field]]
      return values.some((v) => valueMatches(v, candidates, field === 'mode' || field === 'sensor'))
    }
  }
}

export const selectSubjects = (query: Query, subjects: Subject[]) => subjects.filter((s) => matches(query.filter, s))

// --- stages -------------------------------------------------------------------------------------

export interface DataPoint {
  t: number
  avg: number
  min: number
  max: number
}

export interface SeriesData {
  subject: Subject
  points: DataPoint[]
}

export interface ResultSeries {
  key: string
  label: string
  sensorLabel: string
  unit: string
  /** The one subject behind the series; absent for an aggregate of several. */
  subject?: Subject
  points: DataPoint[]
}

const FN_LABEL: Record<AggFn, string> = {
  avg: 'Średnia',
  min: 'Minimum',
  max: 'Maksimum',
  sum: 'Suma',
  count: 'Liczba urządzeń',
}

const groupValue = (s: Subject, by: Field) => s[by]
const groupLabel = (s: Subject, by: Field) => (by === 'mode' ? s.modeLabel : by === 'device' ? s.name : s[by])

export function statOf(points: DataPoint[], by: Stat): number {
  if (points.length === 0) return -Infinity
  if (by === 'last') return points[points.length - 1].avg
  if (by === 'min') return Math.min(...points.map((p) => p.min))
  if (by === 'max') return Math.max(...points.map((p) => p.max))
  return points.reduce((sum, p) => sum + p.avg, 0) / points.length
}

function aggregate(fn: AggFn, at: DataPoint[]): Omit<DataPoint, 't'> {
  const avgs = at.map((p) => p.avg)
  const sum = (xs: number[]) => xs.reduce((a, b) => a + b, 0)
  switch (fn) {
    case 'count':
      return { avg: at.length, min: at.length, max: at.length }
    case 'sum':
      return { avg: sum(avgs), min: sum(at.map((p) => p.min)), max: sum(at.map((p) => p.max)) }
    default: {
      const avg = fn === 'avg' ? sum(avgs) / at.length : fn === 'min' ? Math.min(...avgs) : Math.max(...avgs)
      return { avg, min: Math.min(...at.map((p) => p.min)), max: Math.max(...at.map((p) => p.max)) }
    }
  }
}

/**
 * Runs the stages over the selected series. An aggregation never mixes sensors: it groups by the
 * `by` field and the sensor, aligning points on their time (buckets are the same for every device).
 */
export function applyStages(stages: Stage[], data: SeriesData[]): ResultSeries[] {
  let result: ResultSeries[] = data.map((d) => ({
    key: `${d.subject.device}|${d.subject.sensor}`,
    label: `${d.subject.name}: ${d.subject.sensorLabel}`,
    sensorLabel: d.subject.sensorLabel,
    unit: d.subject.unit,
    subject: d.subject,
    points: d.points,
  }))
  for (const stage of stages) {
    if (stage.kind === 'limit') {
      result = result.slice(0, stage.n)
    } else if (stage.kind === 'top') {
      result = [...result].sort((a, b) => statOf(b.points, stage.by) - statOf(a.points, stage.by)).slice(0, stage.n)
    } else {
      const groups = new Map<string, ResultSeries[]>()
      for (const s of result) {
        const subject = s.subject
        const group = stage.by && subject ? `${groupValue(subject, stage.by)}|` : ''
        const sensor = subject?.sensor ?? s.sensorLabel
        const key = `${stage.fn}|${stage.by === 'sensor' ? '' : group}${sensor}`
        groups.set(key, [...(groups.get(key) ?? []), s])
      }
      result = [...groups].map(([key, members]) => {
        const first = members[0]
        const byTime = new Map<number, DataPoint[]>()
        for (const m of members) for (const p of m.points) byTime.set(p.t, [...(byTime.get(p.t) ?? []), p])
        const points = [...byTime].sort(([a], [b]) => a - b).map(([t, at]) => ({ t, ...aggregate(stage.fn, at) }))
        const of = stage.by && first.subject && stage.by !== 'sensor' ? ` (${groupLabel(first.subject, stage.by)})` : ''
        return {
          key,
          label: `${FN_LABEL[stage.fn]}${of}: ${first.sensorLabel}`,
          sensorLabel: first.sensorLabel,
          unit: stage.fn === 'count' ? '' : first.unit,
          subject: members.length === 1 ? first.subject : undefined,
          points,
        }
      })
    }
  }
  return result
}

// --- suggestions --------------------------------------------------------------------------------

export interface Suggestion {
  label: string
  insert: string
  hint?: string
}

const FIELD_HINT: Record<Field, string> = {
  device: 'ID urządzenia',
  name: 'nazwa urządzenia',
  mode: 'tryb: agriculture, industry, weather',
  sensor: 'czujnik',
  location: 'lokalizacja',
}

/** What can be typed at the caret: fields, values of the field before ":", operators or stages. */
export function suggest(
  text: string,
  caret: number,
  ctx: { values: Partial<Record<Field, string[]>> },
): { from: number; items: Suggestion[] } {
  let start = caret
  while (start > 0 && !/[\s():|"]/.test(text[start - 1])) start--
  const prefix = fold(text.slice(start, caret))
  const starts = (v: string) => fold(v).startsWith(prefix)
  const before = text.slice(0, start)

  // A value: the word right after "field:" (or "field:(… or ").
  const valueOf = /([^\s():|"]+):\(?(?:[^()]*\bor\s+)?$/i.exec(before)
  if (valueOf) {
    const field = fieldOf(valueOf[1])
    const values = field ? (ctx.values[field] ?? []) : []
    const quote = (v: string) => (/[\s():|"]/.test(v) ? `"${v}"` : v)
    return { from: start, items: values.filter(starts).map((v) => ({ label: v, insert: quote(v) })) }
  }

  const pipe = before.lastIndexOf('|')
  if (pipe >= 0) {
    const stageText = before.slice(pipe + 1).trim()
    const words = stageText.split(/\s+/).filter(Boolean)
    const last = words.at(-1)?.toLowerCase()
    let options: string[]
    if (words.length === 0) options = STAGES
    else if (last === 'by') options = words[0].toLowerCase() === 'top' ? STATS : FIELDS
    else if ((AGG_FNS as string[]).includes(words[0].toLowerCase()) && words.length === 1) options = ['by', '|']
    else if (words[0].toLowerCase() === 'top' && words.length === 2) options = ['by', '|']
    else options = ['|']
    return { from: start, items: options.filter(starts).map((o) => ({ label: o, insert: o })) }
  }

  const afterTerm = /[^\s(]\s+$/.test(before) && !/\b(and|or|not)\s+$/i.test(before)
  const fields = FIELDS.map((f) => ({ label: `${f}:`, insert: `${f}:`, hint: FIELD_HINT[f] }))
  const ops = (afterTerm ? ['and', 'or', 'not', '|'] : ['not']).map((o) => ({ label: o, insert: o }))
  return {
    from: start,
    items: [...(afterTerm ? ops : []), ...fields, ...(afterTerm ? [] : ops)].filter((i) => starts(i.label)),
  }
}
