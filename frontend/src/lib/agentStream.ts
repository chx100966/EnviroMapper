// Server-sent events of the agent arrive over fetch (EventSource can't POST or send a token), so the
// stream is split into events here. Pure, so `node --test` runs agentStream.test.ts directly.

/** The complete `data:` events in the buffer, parsed, and the incomplete rest to keep for the next chunk. */
export function splitEvents<T>(buffer: string): { events: T[]; rest: string } {
  const blocks = buffer.replace(/\r\n/g, '\n').split('\n\n')
  const rest = blocks.pop() ?? ''
  const events = blocks.flatMap((block) => {
    const data = block
      .split('\n')
      .filter((line) => line.startsWith('data:'))
      .map((line) => line.slice(5).trimStart())
      .join('\n')
    if (!data) return []
    try {
      return [JSON.parse(data) as T]
    } catch {
      return []
    }
  })
  return { events, rest }
}

/** Reads the response body and calls onEvent for each event as it arrives. */
export async function readEvents<T>(response: Response, onEvent: (event: T) => void): Promise<void> {
  const reader = response.body!.pipeThrough(new TextDecoderStream()).getReader()
  let buffer = ''
  for (;;) {
    const { done, value } = await reader.read()
    if (done) break
    const { events, rest } = splitEvents<T>(buffer + value)
    buffer = rest
    events.forEach(onEvent)
  }
  splitEvents<T>(buffer + '\n\n').events.forEach(onEvent)
}
