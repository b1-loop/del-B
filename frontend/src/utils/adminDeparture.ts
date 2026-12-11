import { formatFullDate, formatTime, formatWhen } from './time.ts'

// Rena funktioner till adminvyn för avgångar (#49). De ligger här för att kunna provas med fasta tider.

const TIME_ZONE = 'Europe/Stockholm'

// Ett format som skriver ut en tidpunkt som den visas på en klocka i Sverige, uppdelad i år, månad, dag, timme och minut.
const partsFormat = new Intl.DateTimeFormat('en-GB', {
  timeZone: TIME_ZONE,
  hourCycle: 'h23',
  year: 'numeric',
  month: 'numeric',
  day: 'numeric',
  hour: 'numeric',
  minute: 'numeric',
})

// Hur många minuter svensk tid ligger före UTC vid en viss tidpunkt: 60 på vintern, 120 på sommaren.
function swedishOffsetMinutes(instant: Date): number {
  const parts = Object.fromEntries(partsFormat.formatToParts(instant).map((part) => [part.type, Number(part.value)]))
  const shownAsUtc = Date.UTC(parts.year, parts.month - 1, parts.day, parts.hour, parts.minute)

  return Math.round((shownAsUtc - instant.getTime()) / 60_000)
}

// Gör om ett klockslag som admin har skrivit i svensk tid till UTC, som API:t vill ha det.
// Värdet kommer från ett fält av typen datetime-local och ser ut som "2026-12-12T08:00".
// Svaret är t.ex. "2026-12-12T07:00:00.000Z", eller null om fältet är tomt eller inte går att tolka.
// Tiden tolkas alltid som svensk tid, oavsett hur datorn är inställd. Det är samma val som när tider visas (utils/time.ts).
export function swedishTimeToUtc(localValue: string): string | null {
  const match = /^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2})/.exec(localValue)
  if (!match) {
    return null
  }

  const [year, month, day, hour, minute] = match.slice(1).map(Number)

  // Först låtsas vi att klockslaget är UTC. Sedan dras skillnaden mot svensk tid ifrån.
  const asIfUtc = Date.UTC(year, month - 1, day, hour, minute)
  let instant = asIfUtc - swedishOffsetMinutes(new Date(asIfUtc)) * 60_000

  // Nära bytet mellan sommar- och vintertid kan skillnaden vara en annan vid den uträknade tidpunkten.
  // Då räknas den om en gång med den skillnad som faktiskt gäller där.
  const offsetThere = swedishOffsetMinutes(new Date(instant))
  instant = asIfUtc - offsetThere * 60_000

  return new Date(instant).toISOString()
}

// Raden med tider i listan över avgångar: "12 dec 08:00 – 12:00", eller med datum på båda när resan går över midnatt.
// En avgång som går ett annat år än i år får årtalet utskrivet, "29 juni 2027 08:00 – 12:00",
// så att en avgång nästa sommar inte ser ut att gå i år.
export function departureTimes(departure: { departsAt: string; arrivesAt: string }, now: Date = new Date()): string {
  // De fyra sista tecknen i "29 juni 2027" är årtalet, räknat i svensk tid.
  const departureYear = formatFullDate(departure.departsAt).slice(-4)
  const thisYear = formatFullDate(now.toISOString()).slice(-4)

  const start =
    departureYear === thisYear
      ? formatWhen(departure.departsAt, now)
      : `${formatFullDate(departure.departsAt)} ${formatTime(departure.departsAt)}`

  return `${start} – ${formatWhen(departure.arrivesAt, new Date(departure.departsAt))}`
}