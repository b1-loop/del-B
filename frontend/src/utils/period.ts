// Perioderna som går att välja i arkivet (US-3.3, wireframe V9), och hur de görs om till ett datum.
// API:t känner inte till namnen på valen. Det tar emot ett datum, "from", och frontend räknar ut det här.

// De tre valen. Stavningen används som värde i listan på sidan.
export type Period = 'year' | 'quarter' | 'month' | 'all'

// Valen i den ordning de visas, med svensk text. "Senaste året" står först och är förvalt,
// eftersom kunden vill kunna se minst ett år bakåt (KF-4).
export const periodOptions: { value: Period; label: string }[] = [
  { value: 'year', label: 'Senaste året' },
  { value: 'month', label: 'Senaste 30 dagarna' },
  { value: 'all', label: 'Allt' },
]

// Valen i mönstervyn (US-3.2), kortast först. "30 dagar" står först och är förvalt, som i storyns första kriterium.
// Ordningen används också för att föreslå nästa längre period när den valda är tom.
export const patternPeriodOptions: { value: Period; label: string }[] = [
  { value: 'month', label: '30 dagar' },
  { value: 'quarter', label: '90 dagar' },
  { value: 'year', label: 'Senaste året' },
]

// Periodens början som text i UTC, t.ex. "2025-12-10T09:00:00.000Z", eller null för "Allt".
// "now" går att skicka in för att funktionen ska kunna provas med en fast tid. Utan den används klockan.
export function periodStart(period: Period, now: Date = new Date()): string | null {
  if (period === 'all') {
    return null
  }

  // En kopia, så att datumet som skickades in inte ändras.
  const start = new Date(now)

  if (period === 'year') {
    // Samma dag och klockslag för ett år sedan. setUTCFullYear räknar i UTC, så svaret beror inte på datorns tidszon.
    start.setUTCFullYear(start.getUTCFullYear() - 1)
  } else {
    // 30 eller 90 dagar bakåt. setUTCDate klarar månadsskiften: dag "minus 20" i december blir en dag i november.
    start.setUTCDate(start.getUTCDate() - (period === 'quarter' ? 90 : 30))
  }

  // toISOString ger alltid UTC med Z på slutet, vilket är det API:t väntar sig.
  return start.toISOString()
}
