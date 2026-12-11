import { describe, expect, it } from 'vitest'
import { monthLabel, targetVerdict } from './metrics.ts'

// Tester för funktionerna bakom avsnittet "Mätvärden" (de två mätvärdena från Del A:s tekniska plan).

describe('monthLabel', () => {
  it('skriver månaden på svenska med året efter', () => {
    expect(monthLabel(2026, 12)).toBe('december 2026')
    expect(monthLabel(2027, 1)).toBe('januari 2027')
  })

  it('räknar månader från 1, som API:t lämnar dem', () => {
    expect(monthLabel(2026, 3)).toBe('mars 2026')
    expect(monthLabel(2026, 10)).toBe('oktober 2026')
  })

  it.each([0, 13, -1])('kraschar inte på ett tal utanför 1–12 (%i)', (month) => {
    expect(monthLabel(2026, month)).toBe(`månad ${month} 2026`)
  })
})

describe('targetVerdict', () => {
  it('säger att målet nås när andelen är över målet', () => {
    expect(targetVerdict(95, 90)).toBe('reached')
  })

  it('räknar exakt på målet som nått, eftersom målet är "minst"', () => {
    expect(targetVerdict(90, 90)).toBe('reached')
  })

  it('säger att målet inte nås när andelen är under målet', () => {
    expect(targetVerdict(89, 90)).toBe('missed')
    expect(targetVerdict(0, 90)).toBe('missed')
  })

  it('skiljer "inget att räkna på" från 0 %', () => {
    expect(targetVerdict(null, 90)).toBe('none')
  })
})