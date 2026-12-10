import { describe, expect, it } from 'vitest'
import { periodStart } from './period.ts'

// Tester för periodStart, som gör om valet av period i arkivet till datumet som skickas till API:t (US-3.3).
// "now" skickas in, så att testerna ger samma svar vilken dag de än körs.

describe('periodStart', () => {
  const now = new Date('2026-12-10T09:30:00Z')

  it('ger samma dag och klockslag ett år tidigare för "Senaste året"', () => {
    expect(periodStart('year', now)).toBe('2025-12-10T09:30:00.000Z')
  })

  it('ger 30 dagar tidigare för "Senaste 30 dagarna", över ett månadsskifte', () => {
    expect(periodStart('month', now)).toBe('2026-11-10T09:30:00.000Z')
  })

  it('ger 90 dagar tidigare för "90 dagar"', () => {
    expect(periodStart('quarter', now)).toBe('2026-09-11T09:30:00.000Z')
  })

  it('ger null för "Allt", så att ingen gräns skickas', () => {
    expect(periodStart('all', now)).toBeNull()
  })

  it('klarar ett årsskifte: 30 dagar före den 15 januari är i december året innan', () => {
    expect(periodStart('month', new Date('2027-01-15T12:00:00Z'))).toBe('2026-12-16T12:00:00.000Z')
  })

  it('ändrar inte datumet som skickades in', () => {
    const original = new Date('2026-12-10T09:30:00Z')

    periodStart('year', original)

    expect(original.toISOString()).toBe('2026-12-10T09:30:00.000Z')
  })
})
