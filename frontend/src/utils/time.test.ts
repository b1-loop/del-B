import { describe, expect, it } from 'vitest'
import { formatDate, formatFullDate, formatTime, formatWhen, isSameDay } from './time.ts'

// Tester för hjälpfunktionerna som gör om tider från API:t till text.
// API:t skickar alltid UTC, och appen visar alltid svensk tid, oavsett hur datorn eller telefonen är inställd.
// Det är just det testerna bevisar: de ger samma svar på en dator i Sverige och på CI-servern, som går på UTC.
//
// De tre orden från Vitest:
// "describe" samlar tester som hör ihop under en rubrik,
// "it" är ett test, med en mening som säger vad som ska gälla,
// "expect(x).toBe(y)" är kontrollen: testet blir rött om x inte är y.

describe('formatTime', () => {
  it('visar klockslaget i svensk vintertid, en timme efter UTC', () => {
    expect(formatTime('2026-12-09T18:10:00Z')).toBe('19:10')
  })

  it('visar klockslaget i svensk sommartid, två timmar efter UTC', () => {
    expect(formatTime('2026-07-01T18:10:00Z')).toBe('20:10')
  })

  it('visar tiden efter midnatt med nollor, inte som 24', () => {
    expect(formatTime('2026-12-08T23:30:00Z')).toBe('00:30')
  })
})

describe('formatDate', () => {
  it('visar dag och månad utan punkt efter månaden, som i wireframen', () => {
    expect(formatDate('2026-12-08T12:00:00Z')).toBe('8 dec')
  })

  it('visar det svenska datumet när det redan är nästa dag i Sverige', () => {
    // 23:30 UTC den 8 december är 00:30 den 9 december i Sverige.
    expect(formatDate('2026-12-08T23:30:00Z')).toBe('9 dec')
  })
})

describe('formatFullDate', () => {
  it('visar dag, månad och år utan punkt efter månaden', () => {
    expect(formatFullDate('2025-11-12T12:00:00Z')).toBe('12 nov 2025')
  })

  it('visar det svenska året när det redan är nyår i Sverige', () => {
    // 23:30 UTC på nyårsafton är 00:30 den 1 januari i Sverige.
    expect(formatFullDate('2025-12-31T23:30:00Z')).toBe('1 jan 2026')
  })
})

describe('isSameDay', () => {
  it('är sant för två tider samma svenska dag, fast de ligger på olika dagar i UTC', () => {
    // 23:30 UTC den 8:e är 00:30 den 9:e i Sverige, alltså samma dag som klockan 11 den 9:e.
    const now = new Date('2026-12-09T10:00:00Z')

    expect(isSameDay('2026-12-08T23:30:00Z', now)).toBe(true)
  })

  it('är falskt för två tider på olika svenska dagar, fast de ligger på samma dag i UTC', () => {
    // 22:30 UTC är 23:30 den 9:e i Sverige. 23:30 UTC är 00:30 den 10:e.
    const now = new Date('2026-12-09T23:30:00Z')

    expect(isSameDay('2026-12-09T22:30:00Z', now)).toBe(false)
  })
})

describe('formatWhen', () => {
  // "now" skickas in, så att testet inte beror på vilken dag det körs.
  const now = new Date('2026-12-09T20:00:00Z')

  it('visar bara klockslaget för något som hände i dag', () => {
    expect(formatWhen('2026-12-09T18:10:00Z', now)).toBe('19:10')
  })

  it('visar datum och klockslag för något som hände en annan dag', () => {
    expect(formatWhen('2026-12-08T18:10:00Z', now)).toBe('8 dec 19:10')
  })
})
