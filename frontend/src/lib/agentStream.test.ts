import assert from 'node:assert/strict'
import { test } from 'node:test'
import { splitEvents } from './agentStream.ts'

test('complete events are parsed and the incomplete tail is kept', () => {
  const { events, rest } = splitEvents<{ type: string }>('data: {"type":"text"}\n\ndata: {"type":"do')
  assert.deepEqual(events, [{ type: 'text' }])
  assert.equal(rest, 'data: {"type":"do')
  assert.deepEqual(splitEvents(rest + 'ne"}\n\n').events, [{ type: 'done' }])
})

test('CRLF, comments and broken JSON do not break the stream', () => {
  const { events } = splitEvents(': ping\r\n\r\ndata: {oops\n\ndata: {"type":"done"}\r\n\r\n')
  assert.deepEqual(events, [{ type: 'done' }])
})
