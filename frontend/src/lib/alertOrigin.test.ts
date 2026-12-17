import assert from 'node:assert/strict'
import { test } from 'node:test'
import { alertOrigin, originLabel } from './alertOrigin.ts'

test('alerts tell thresholds, ML alone and ML decided by the LLM apart', () => {
  assert.equal(alertOrigin({ source: 'threshold', escalation: null }), 'threshold')
  assert.equal(alertOrigin({ source: 'ai', escalation: null }), 'ml')
  assert.equal(alertOrigin({ source: 'ai' }), 'ml')
  assert.equal(alertOrigin({ source: 'ai', escalation: 'llm' }), 'llm')
  assert.equal(alertOrigin({ source: 'ai', escalation: 'fallback' }), 'fallback')
})

test('the label names the deciding LLM', () => {
  assert.equal(
    originLabel({ source: 'ai', escalation: 'llm', escalationModel: 'gemini-3.5-flash-lite' }),
    'ML → LLM (gemini-3.5-flash-lite)',
  )
  assert.equal(originLabel({ source: 'ai', escalation: null }), 'ML')
})
