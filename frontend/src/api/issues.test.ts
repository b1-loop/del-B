import { describe, expect, it } from 'vitest'
import { ApiError } from './client.ts'
import { getDuplicate } from './issues.ts'

// Tester för getDuplicate, som avgör om ett fel från logIssue är en dubblettvarning (US-1.3)
// och i så fall lämnar det befintliga problemet. Funktionen anropar inget, så här behövs inga låtsasversioner:
// testerna bygger ett fel för hand och ser vad funktionen svarar.

// Det befintliga problemet, i formen som API:t skickar det.
const existingIssue = {
  id: 12,
  location: 'Hytt 7312',
  categoryName: 'Hytt',
  createdByName: 'Anton',
  createdAt: '2026-12-10T09:04:00Z',
  isRecurring: false,
}

describe('getDuplicate', () => {
  it('lämnar det befintliga problemet ur ett 409 med existingIssue', () => {
    const error = new ApiError(409, 'Det finns redan ett öppet problem på den här platsen.', undefined, { existingIssue })

    expect(getDuplicate(error)).toEqual(existingIssue)
  })

  it('svarar null för ett 409 utan existingIssue', () => {
    // Så ser det ut när ett problem har ändrats av någon annan (US-1.6). Det är också 409, men ingen dubblett.
    const error = new ApiError(409, 'Problemet har ändrats sedan du öppnade det.', undefined, { title: 'Problemet har ändrats' })

    expect(getDuplicate(error)).toBeNull()
  })

  it('svarar null när existingIssue finns men statuskoden inte är 409', () => {
    const error = new ApiError(400, 'Något annat.', undefined, { existingIssue })

    expect(getDuplicate(error)).toBeNull()
  })

  // it.each kör samma test en gång per rad. Här: tre sorters skräp i fältet, som inte ska tas för ett problem.
  it.each([[null], ['Hytt 7312'], [{ location: 'Hytt 7312' }]])('svarar null när existingIssue är %j', (value) => {
    const error = new ApiError(409, 'Konflikt.', undefined, { existingIssue: value })

    expect(getDuplicate(error)).toBeNull()
  })

  it('svarar null för fel som inte kommer från API:t', () => {
    expect(getDuplicate(new Error('Något helt annat'))).toBeNull()
    expect(getDuplicate(undefined)).toBeNull()
  })
})
