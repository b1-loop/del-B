import { describe, expect, it } from 'vitest'
import { counterText, durationChoices, messageTimes } from './message.ts'

// Tester för räknaren och tidsvalen i vyn "Meddelande" (US-4.1, wireframe V7).
// Tiderna är i UTC. I december är svensk tid en timme före, så 19:00 UTC visas som 20:00.

describe('counterText', () => {
  it('visar antalet tecken av 200', () => {
    expect(counterText('Restaurangen stänger 21:00 ikväll.')).toBe('34 / 200 tecken')
  })

  it('visar noll för ett tomt fält', () => {
    expect(counterText('')).toBe('0 / 200 tecken')
  })
})

describe('durationChoices', () => {
  const now = new Date('2026-12-10T19:00:00Z')

  it('visar alla fyra valen med klockslag när det är långt kvar till ankomsten', () => {
    expect(durationChoices(now, '2026-12-11T08:15:00Z')).toEqual([
      { value: 'ThirtyMinutes', label: '30 minuter (till 20:30)' },
      { value: 'OneHour', label: '1 timme (till 21:00)' },
      { value: 'TwoHours', label: '2 timmar (till 22:00)' },
      { value: 'UntilArrival', label: 'Till ankomst (11 dec 09:15)' },
    ])
  })

  it('tar bort val som går förbi ankomsten', () => {
    // 45 minuter kvar: bara 30 minuter ryms före ankomsten.
    expect(durationChoices(now, '2026-12-10T19:45:00Z')).toEqual([
      { value: 'ThirtyMinutes', label: '30 minuter (till 20:30)' },
      { value: 'UntilArrival', label: 'Till ankomst (20:45)' },
    ])
  })

  it('tar bort ett val som slutar exakt vid ankomsten, eftersom "Till ankomst" är samma sak', () => {
    const values = durationChoices(now, '2026-12-10T20:00:00Z').map((choice) => choice.value)

    expect(values).toEqual(['ThirtyMinutes', 'UntilArrival'])
  })

  it('har bara "Till ankomst" kvar när mindre än en halvtimme återstår', () => {
    expect(durationChoices(now, '2026-12-10T19:20:00Z')).toEqual([{ value: 'UntilArrival', label: 'Till ankomst (20:20)' }])
  })
})

describe('messageTimes', () => {
  const now = new Date('2026-12-10T19:00:00Z')

  it('visar när meddelandet skickades och hur länge det visas', () => {
    const message = { sentAt: '2026-12-10T18:30:00Z', visibleUntil: '2026-12-10T20:30:00Z' }

    expect(messageTimes(message, now)).toBe('Skickat 19:30 · visas till 21:30')
  })

  it('skriver ut datumet när sluttiden är en annan dag', () => {
    const message = { sentAt: '2026-12-10T18:30:00Z', visibleUntil: '2026-12-11T08:15:00Z' }

    expect(messageTimes(message, now)).toBe('Skickat 19:30 · visas till 11 dec 09:15')
  })
})