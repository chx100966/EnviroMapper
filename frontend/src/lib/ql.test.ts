import assert from 'node:assert/strict'
import test from 'node:test'
import { applyStages, matches, parseQuery, QueryError, selectSubjects, suggest, type Subject } from './ql.ts'

const subject = (device: string, mode: string, sensor: string, extra: Partial<Subject> = {}): Subject => ({
  device,
  name: device,
  mode,
  modeLabel: { agriculture: 'Rolnictwo', industry: 'Przemysł / UR', weather: 'Pogoda' }[mode] ?? mode,
  sensor,
  sensorLabel: sensor,
  unit: '',
  location: '',
  ...extra,
})

const pump = subject('pump-1', 'industry', 'vibration', { name: 'Pompa linii 1', location: 'Hala B' })
const pumpT = subject('pump-1', 'industry', 'temperature', { name: 'Pompa linii 1', location: 'Hala B' })
const fan = subject('fan-2', 'industry', 'vibration', { name: 'Wentylator', location: 'Hala C' })
const station = subject('ws-01', 'weather', 'temperature', { name: 'Stacja Łódź', location: 'Łódź' })
const all = [pump, pumpT, fan, station]
const pick = (q: string) => selectSubjects(parseQuery(q), all).map((s) => `${s.device}/${s.sensor}`)

test('field terms, implicit and explicit and, or, not and parentheses', () => {
  assert.deepEqual(pick('mode:industry sensor:vibration'), ['pump-1/vibration', 'fan-2/vibration'])
  assert.deepEqual(pick('mode:industry and sensor:vibration'), ['pump-1/vibration', 'fan-2/vibration'])
  assert.deepEqual(pick('mode:weather or device:fan-2'), ['fan-2/vibration', 'ws-01/temperature'])
  assert.deepEqual(pick('mode:industry and not (device:pump-1 and sensor:vibration)'), [
    'pump-1/temperature',
    'fan-2/vibration',
  ])
})

test('value lists, wildcards, quotes, labels and case are all accepted', () => {
  assert.deepEqual(pick('sensor:(vibration or temperature) location:"hala b"'), [
    'pump-1/vibration',
    'pump-1/temperature',
  ])
  assert.deepEqual(pick('device:pump*'), ['pump-1/vibration', 'pump-1/temperature'])
  assert.deepEqual(pick('mode:pogoda'), ['ws-01/temperature'])
  assert.deepEqual(pick('MODE:Industry AND SENSOR:VIBRATION'), ['pump-1/vibration', 'fan-2/vibration'])
})

test('Polish field names and a bare word searching name, id and location', () => {
  assert.deepEqual(pick('tryb:pogoda czujnik:temperature'), ['ws-01/temperature'])
  assert.deepEqual(pick('lodz'), ['ws-01/temperature'])
  assert.deepEqual(pick('wentylator'), ['fan-2/vibration'])
})

test('an empty filter selects everything', () => {
  assert.equal(pick('').length, 4)
  assert.equal(pick('  | avg').length, 4)
})

test('stages after the pipe', () => {
  assert.deepEqual(parseQuery('sensor:vibration | avg by mode | top 3 by max | limit 2').stages, [
    { kind: 'agg', fn: 'avg', by: 'mode' },
    { kind: 'top', n: 3, by: 'max' },
    { kind: 'limit', n: 2 },
  ])
  assert.deepEqual(parseQuery('| max').stages, [{ kind: 'agg', fn: 'max', by: null }])
  assert.deepEqual(parseQuery('| top 5').stages, [{ kind: 'top', n: 5, by: 'avg' }])
})

test('errors say what is wrong and where', () => {
  const fails = (q: string, message: RegExp, pos: number) =>
    assert.throws(
      () => parseQuery(q),
      (e: unknown) => e instanceof QueryError && message.test(e.message) && e.pos === pos,
      q,
    )
  fails('colour:red', /Nieznane pole „colour”/, 0)
  fails('mode:', /Brak wartości/, 5)
  fails('(mode:industry', /Brak „\)”/, 14)
  fails('mode:industry and', /Brak warunku/, 17)
  fails('sensor:x | median', /Nieznany etap „median”/, 11)
  fails('| top x', /liczb/, 6)
  fails('mode:"industry', /cudzysłowu/, 5)
})

test('matches uses the subject fields', () => {
  assert.equal(matches(parseQuery('location:hala*').filter, pump), true)
  assert.equal(matches(parseQuery('location:hala*').filter, station), false)
  assert.equal(matches(null, station), true)
})

const series = (s: Subject, values: (number | null)[]) => ({
  subject: s,
  points: values.flatMap((v, i) => (v === null ? [] : [{ t: i * 1000, avg: v, min: v - 1, max: v + 1 }])),
})

test('aggregation groups by field and sensor, aligned on time', () => {
  const data = [series(pump, [1, 2, 3]), series(fan, [3, 4, null]), series(pumpT, [50, 60, 70])]
  const avg = applyStages(parseQuery('| avg').stages, data)
  // Different sensors never mix: one series per sensor.
  assert.deepEqual(
    avg.map((s) => [s.key, s.points.map((p) => p.avg)]),
    [
      ['avg|vibration', [2, 3, 3]],
      ['avg|temperature', [50, 60, 70]],
    ],
  )
  const max = applyStages(parseQuery('| max by device').stages, data)
  assert.equal(max.length, 3)
  assert.deepEqual(
    max[0].points.map((p) => p.max),
    [2, 3, 4],
  )
  const count = applyStages(parseQuery('sensor:vibration | count').stages, data.slice(0, 2))
  assert.deepEqual(
    count[0].points.map((p) => p.avg),
    [2, 2, 1],
  )
  const sum = applyStages(parseQuery('| sum by mode').stages, data.slice(0, 2))
  assert.deepEqual(
    sum[0].points.map((p) => p.avg),
    [4, 6, 3],
  )
})

test('top and limit keep the series with the highest statistic', () => {
  const data = [series(pump, [1, 9]), series(fan, [5, 5]), series(station, [2, 2])]
  assert.deepEqual(
    applyStages(parseQuery('| top 2 by max').stages, data).map((s) => s.subject?.device),
    ['pump-1', 'fan-2'],
  )
  assert.deepEqual(
    applyStages(parseQuery('| top 1 by last').stages, data).map((s) => s.subject?.device),
    ['pump-1'],
  )
  assert.equal(applyStages(parseQuery('| limit 1').stages, data).length, 1)
})

test('suggestions follow what is being typed', () => {
  const ctx = { values: { mode: ['industry', 'weather'], sensor: ['vibration', 'temperature'], device: ['pump-1'] } }
  const labels = (text: string) => suggest(text, text.length, ctx).items.map((i) => i.label)
  assert.ok(labels('mo').includes('mode:'))
  assert.deepEqual(labels('mode:in'), ['industry'])
  assert.deepEqual(suggest('mode:in', 7, ctx).from, 5)
  assert.ok(labels('sensor:vibration | ').includes('avg'))
  assert.ok(labels('sensor:vibration ').includes('and'))
})
