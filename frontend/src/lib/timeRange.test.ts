// Run with `npm test` (node --test, type stripping: no extra tooling).
import assert from 'node:assert/strict'
import test from 'node:test'
import { MAX_RANGE_MS, resolveRange, resolveTime, shiftRange, zoomOutRange } from './timeRange.ts'

const now = Date.UTC(2026, 0, 10, 12)
const hour = 3_600_000

test('resolveTime parses relative, epoch and ISO values', () => {
  assert.equal(resolveTime('now', now), now)
  assert.equal(resolveTime('now-15m', now), now - 15 * 60_000)
  assert.equal(resolveTime('now-6h', now), now - 6 * hour)
  assert.equal(resolveTime('now-7d', now), now - 7 * 24 * hour)
  assert.equal(resolveTime('1700000000000', now), 1_700_000_000_000)
  assert.equal(resolveTime('2026-01-10T12:00:00Z', now), now)
  assert.equal(resolveTime('now-6x', now), null)
  assert.equal(resolveTime('garbage', now), null)
})

test('resolveRange rejects empty, inverted and too long ranges', () => {
  assert.deepEqual(resolveRange({ from: 'now-1h', to: 'now' }, now), { from: now - hour, to: now })
  assert.equal(resolveRange({ from: 'now', to: 'now-1h' }, now), null)
  assert.equal(resolveRange({ from: 'now', to: 'now' }, now), null)
  assert.equal(resolveRange({ from: String(now - MAX_RANGE_MS - 1), to: String(now) }, now), null)
  assert.equal(resolveRange({ from: 'x', to: 'now' }, now), null)
})

test('shiftRange moves by half a span and stops at now', () => {
  const range = { from: now - 4 * hour, to: now - 2 * hour }
  assert.deepEqual(shiftRange(range, -1, now), { from: String(now - 5 * hour), to: String(now - 3 * hour) })
  assert.deepEqual(shiftRange(range, 1, now), { from: String(now - 3 * hour), to: String(now - hour) })
  assert.deepEqual(shiftRange({ from: now - hour, to: now }, 1, now), { from: String(now - hour), to: String(now) })
})

test('zoomOutRange doubles the span, capped and clamped to now', () => {
  assert.deepEqual(zoomOutRange({ from: now - 4 * hour, to: now - 2 * hour }, now), {
    from: String(now - 5 * hour),
    to: String(now - hour),
  })
  const wide = zoomOutRange({ from: now - MAX_RANGE_MS, to: now }, now)
  assert.equal(Number(wide.to) - Number(wide.from), MAX_RANGE_MS)
})

test('aiWindow reaches half a span into the future only for a window that follows now', async () => {
  const { aiWindow } = await import('./timeRange.ts')
  const r = { from: now - 2 * hour, to: now }
  assert.deepEqual(aiWindow({ from: 'now-2h', to: 'now' }, r), { from: now - 2 * hour, to: now + hour })
  assert.deepEqual(aiWindow({ from: String(r.from), to: String(r.to) }, r), r)
  const long = { from: now - MAX_RANGE_MS, to: now }
  assert.equal(aiWindow({ from: 'now-90d', to: 'now' }, long).to, now)
})
