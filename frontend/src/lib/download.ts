import { toCsv, type Cell } from './csv'

/** Saves text as a file (a BOM first, so Excel reads Polish letters as UTF-8). */
export function downloadCsv(name: string, rows: Cell[][]) {
  const blob = new Blob(['\uFEFF', toCsv(rows)], { type: 'text/csv;charset=utf-8' })
  const link = document.createElement('a')
  link.href = URL.createObjectURL(blob)
  link.download = `${name}.csv`
  link.click()
  URL.revokeObjectURL(link.href)
}
