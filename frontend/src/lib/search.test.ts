import assert from 'node:assert/strict'
import { test } from 'node:test'
import { filterCommands, fold, type Command } from './search.ts'

const cmd = (id: string, label: string, keywords = ''): Command => ({ id, label, keywords, icon: 'cpu', run: () => {} })
const commands = [
  cmd('a', 'Stacja Łódź Bałuty', 'ws-01'),
  cmd('b', 'Pompa linii 2', 'pump-2 przemysł'),
  cmd('c', 'Alerty'),
]

test('fold drops case and Polish diacritics', () => {
  assert.equal(fold('ŁÓDŹ Żółć'), 'lodz zolc')
})

test('every word of the query has to match, in any field', () => {
  assert.deepEqual(
    filterCommands(commands, 'lodz baluty').map((c) => c.id),
    ['a'],
  )
  assert.deepEqual(
    filterCommands(commands, 'przemysl 2').map((c) => c.id),
    ['b'],
  )
  assert.deepEqual(filterCommands(commands, 'ws-01 pompa'), [])
})

test('an empty query lists everything', () => {
  assert.equal(filterCommands(commands, '   ').length, 3)
})
