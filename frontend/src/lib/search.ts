/** Icon is a type parameter so this file stays free of components (tests compile it without JSX). */
export interface Command<Icon extends string = string> {
  id: string
  label: string
  hint?: string
  icon: Icon
  /** Extra words the search matches (ids, locations, synonyms). */
  keywords?: string
  run: () => void
}

/** Lower case without Polish diacritics, so "lodz" finds "Łódź". */
export const fold = (v: string) =>
  v
    .toLowerCase()
    .normalize('NFD')
    .replace(/\p{Diacritic}/gu, '')
    .replace(/ł/g, 'l')

/** Commands whose text holds every word of the query, in the given order. */
export function filterCommands<C extends Command>(commands: C[], query: string): C[] {
  const words = fold(query).split(/\s+/).filter(Boolean)
  if (words.length === 0) return commands
  return commands.filter((c) => {
    const text = fold(`${c.label} ${c.hint ?? ''} ${c.keywords ?? ''}`)
    return words.every((w) => text.includes(w))
  })
}
