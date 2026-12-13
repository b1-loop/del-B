import { describe, expect, it } from 'vitest'
import { barPercent, distinctRoutes } from './patterns.ts'

// Tester för räknefunktionerna bakom mönstervyn (US-3.2).

describe('barPercent', () => {
  it('ger den största kategorin hela bredden', () => {
    expect(barPercent(14, 14)).toBe(100)
  })

  it('ger en mindre kategori sin andel av den största, avrundad', () => {
    expect(barPercent(8, 14)).toBe(57)
    expect(barPercent(5, 14)).toBe(36)
  })

  it('låter en mycket liten stapel synas ändå', () => {
    expect(barPercent(1, 200)).toBe(4)
  })

  it.each([
    [0, 14],
    [3, 0],
    [0, 0],
  ])('ger 0 för %i av %i, utan att dela med noll', (count, max) => {
    expect(barPercent(count, max)).toBe(0)
  })
})

describe('distinctRoutes', () => {
  it('ger varje rutt en gång, i den ordning de först dyker upp', () => {
    const workplaces = [
      { routeId: 1, routeName: 'Göteborg–Frederikshavn' },
      { routeId: 1, routeName: 'Göteborg–Frederikshavn' },
      { routeId: 4, routeName: 'Testrutt Norra' },
      { routeId: 1, routeName: 'Göteborg–Frederikshavn' },
    ]

    expect(distinctRoutes(workplaces)).toEqual([
      { id: 1, name: 'Göteborg–Frederikshavn' },
      { id: 4, name: 'Testrutt Norra' },
    ])
  })

  it('ger en tom lista när det inte finns några arbetsplatser', () => {
    expect(distinctRoutes([])).toEqual([])
  })
})
