import assert from 'node:assert/strict'
import test from 'node:test'
import { movePanel, panelsOf, type Panel } from './dashboards.ts'

test('panelsOf keeps valid panels and fills in what is missing', () => {
  const panels = panelsOf({
    panels: [
      { id: 'a', type: 'stat', title: 'Drgania', query: 'sensor:vibration | max', width: 1, stat: 'max' },
      { type: 'timeseries', query: 'mode:weather' },
      { type: 'pie', query: 'x' },
      'nonsense',
      { id: 'c', type: 'alerts', width: 7, stat: 'median' },
    ],
  })
  assert.deepEqual(
    panels.map((p) => [p.type, p.query, p.width, p.stat]),
    [
      ['stat', 'sensor:vibration | max', 1, 'max'],
      ['timeseries', 'mode:weather', 1, 'last'],
      ['alerts', '', 1, 'last'],
    ],
  )
  assert.equal(panels[0].id, 'a')
  assert.ok(panels[1].id.length > 0)
  assert.deepEqual(panelsOf(null), [])
  assert.deepEqual(panelsOf({ panels: 'x' }), [])
})

test('movePanel moves within bounds', () => {
  const list = ['a', 'b', 'c'].map((id) => ({ id }) as Panel)
  assert.deepEqual(
    movePanel(list, 0, 1).map((p) => p.id),
    ['b', 'a', 'c'],
  )
  assert.deepEqual(
    movePanel(list, 2, -1).map((p) => p.id),
    ['a', 'c', 'b'],
  )
  assert.equal(movePanel(list, 0, -1), list)
  assert.equal(movePanel(list, 2, 1), list)
})
