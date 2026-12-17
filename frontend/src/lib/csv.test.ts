import assert from 'node:assert/strict'
import test from 'node:test'
import { toCsv } from './csv.ts'

test('quotes text, leaves numbers, empties null', () => {
  assert.equal(
    toCsv([
      ['a', 'b'],
      ['x "y"', 1.5],
      [null, undefined],
    ]),
    '"a","b"\r\n"x ""y""",1.5\r\n,',
  )
})

test('neutralises spreadsheet formulas in text cells', () => {
  assert.equal(
    toCsv([['=HYPERLINK("x")', '+1', '-2', '@SUM(A1)', 'ok']]),
    `"'=HYPERLINK(""x"")","'+1","'-2","'@SUM(A1)","ok"`,
  )
  assert.equal(toCsv([[-2]]), '-2')
})
