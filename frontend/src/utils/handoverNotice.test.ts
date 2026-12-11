import { describe, expect, it } from 'vitest'
import { handoverNotice } from './handoverNotice.ts'

// Tester för texten i rutan om väntande överlämningar (US-2.2) och påminnelsen efter 30 minuter (US-2.3).

const onTime = { isOverdue: false }
const overdue = { isOverdue: true }

describe('handoverNotice', () => {
  it('säger ingenting när inget väntar', () => {
    expect(handoverNotice([])).toEqual({ kind: 'none' })
  })

  it('säger att en överlämning väntar när den inte är försenad', () => {
    expect(handoverNotice([onTime])).toEqual({ kind: 'pending', text: 'Du har en överlämning att kvittera.' })
  })

  it('räknar alla som väntar när ingen är försenad', () => {
    expect(handoverNotice([onTime, onTime, onTime])).toEqual({ kind: 'pending', text: 'Du har 3 överlämningar att kvittera.' })
  })

  it('påminner när en överlämning har väntat i över 30 minuter (US-2.3)', () => {
    expect(handoverNotice([overdue])).toEqual({
      kind: 'reminder',
      text: 'Påminnelse: en överlämning har väntat på din kvittering i över 30 minuter.',
    })
  })

  it('låter påminnelsen gå före, och räknar bara de försenade', () => {
    expect(handoverNotice([overdue, onTime])).toEqual({
      kind: 'reminder',
      text: 'Påminnelse: en överlämning har väntat på din kvittering i över 30 minuter.',
    })
  })

  it('skriver antalet när flera är försenade', () => {
    expect(handoverNotice([overdue, overdue, onTime])).toEqual({
      kind: 'reminder',
      text: 'Påminnelse: 2 överlämningar har väntat på din kvittering i över 30 minuter.',
    })
  })
})
