import { describe, expect, it } from 'vitest'
import { departureTimes, swedishTimeToUtc } from './adminDeparture.ts'

// Tester för adminvyns hjälpfunktioner (#49).

describe('swedishTimeToUtc', () => {
  it('drar ifrån en timme på vintern', () => {
    expect(swedishTimeToUtc('2026-12-12T08:00')).toBe('2026-12-12T07:00:00.000Z')
  })

  it('drar ifrån två timmar på sommaren', () => {
    expect(swedishTimeToUtc('2026-07-01T08:00')).toBe('2026-07-01T06:00:00.000Z')
  })

  it('byter datum när klockslaget ligger strax efter midnatt', () => {
    expect(swedishTimeToUtc('2026-12-12T00:30')).toBe('2026-12-11T23:30:00.000Z')
  })

  it('räknar rätt på båda sidor om bytet till sommartid', () => {
    // Natten till den 28 mars 2027 flyttas klockan från 02:00 till 03:00.
    expect(swedishTimeToUtc('2027-03-28T01:30')).toBe('2027-03-28T00:30:00.000Z')
    expect(swedishTimeToUtc('2027-03-28T03:30')).toBe('2027-03-28T01:30:00.000Z')
  })

  it('svarar null för ett tomt fält och för något som inte är en tid', () => {
    expect(swedishTimeToUtc('')).toBeNull()
    expect(swedishTimeToUtc('i morgon')).toBeNull()
  })
})

describe('departureTimes', () => {
  const now = new Date('2026-12-10T19:00:00Z')

  it('skriver datumet en gång när resan slutar samma dag', () => {
    expect(departureTimes({ departsAt: '2026-12-12T07:00:00Z', arrivesAt: '2026-12-12T11:00:00Z' }, now)).toBe('12 dec 08:00 – 12:00')
  })

  it('skriver datumet på båda när resan går över midnatt', () => {
    expect(departureTimes({ departsAt: '2026-12-12T17:45:00Z', arrivesAt: '2026-12-13T08:15:00Z' }, now)).toBe('12 dec 18:45 – 13 dec 09:15')
  })

  it('skriver ut årtalet för en avgång som går ett annat år', () => {
    expect(departureTimes({ departsAt: '2027-06-29T06:00:00Z', arrivesAt: '2027-06-29T10:00:00Z' }, now)).toBe('29 juni 2027 08:00 – 12:00')
  })

  it('skriver bara klockslag för en resa som går i dag', () => {
    expect(departureTimes({ departsAt: '2026-12-10T20:00:00Z', arrivesAt: '2026-12-10T22:00:00Z' }, now)).toBe('21:00 – 23:00')
  })
})