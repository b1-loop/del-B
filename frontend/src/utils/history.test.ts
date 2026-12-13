import { describe, expect, it } from 'vitest'
import type { IssueHistoryItem } from '../api/issues.ts'
import { describePrevious } from './history.ts'

// Tester för describePrevious, som gör om det som stod före en rättning till text i historiken (US-1.8, MB-7).

// En rättning där inget fält har ett tidigare värde. Varje test fyller i de fält det gäller.
const correction: IssueHistoryItem = {
  type: 'Corrected',
  toStatus: null,
  comment: null,
  userName: 'Ida',
  at: '2026-12-13T18:10:00Z',
  previousCategoryName: null,
  previousLocation: null,
  previousSeverity: null,
  previousDescription: null,
}

describe('describePrevious', () => {
  it('visar alla fyra fälten i formulärets ordning när allt rättades', () => {
    const item: IssueHistoryItem = {
      ...correction,
      previousDescription: 'Låset går inte att låsa.',
      previousSeverity: 'Low',
      previousLocation: 'Hytt 7321',
      previousCategoryName: 'Hytt',
    }

    expect(describePrevious(item)).toEqual([
      'Kategori: Hytt',
      'Plats: Hytt 7321',
      'Svårighetsgrad: Låg',
      'Beskrivning: Låset går inte att låsa.',
    ])
  })

  it('visar bara det fält som ändrades', () => {
    expect(describePrevious({ ...correction, previousLocation: 'Hytt 7321' })).toEqual(['Plats: Hytt 7321'])
  })

  it.each([
    ['Low', 'Svårighetsgrad: Låg'],
    ['Medium', 'Svårighetsgrad: Medel'],
    ['High', 'Svårighetsgrad: Hög'],
  ] as const)('skriver svårighetsgraden %s på svenska', (severity, expected) => {
    expect(describePrevious({ ...correction, previousSeverity: severity })).toEqual([expected])
  })

  it('ger en tom lista för en händelse som inte är en rättning', () => {
    expect(describePrevious({ ...correction, type: 'Comment', comment: 'Tekniker kallad.' })).toEqual([])
  })
})
