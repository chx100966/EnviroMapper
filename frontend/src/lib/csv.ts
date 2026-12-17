// CSV for exports. Text is quoted, and text a spreadsheet would run as a formula (=, +, -, @) gets
// a leading apostrophe: device names and messages are typed by users.

export type Cell = string | number | null | undefined

const cell = (v: Cell) => {
  if (v === null || v === undefined) return ''
  if (typeof v === 'number') return String(v)
  const safe = /^[=+\-@\t\r]/.test(v) ? `'${v}` : v
  return `"${safe.replaceAll('"', '""')}"`
}

export const toCsv = (rows: Cell[][]) => rows.map((r) => r.map(cell).join(',')).join('\r\n')
