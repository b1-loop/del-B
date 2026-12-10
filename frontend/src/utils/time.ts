// Hjälpfunktioner som gör om tider från API:t till text för visning.
// API:t skickar alltid tider i UTC, t.ex. "2026-12-09T18:10:00Z". Här görs de om till svensk tid.
// Tidszonen är fast satt till Sverige och läses inte från telefonens inställning,
// så att alla på samma fartyg ser samma klockslag även om en telefon skulle vara felinställd.

const TIME_ZONE = 'Europe/Stockholm'

// Intl.DateTimeFormat är webbläsarens inbyggda verktyg för datum och tid. Det kan tidszoner och sommartid,
// så vi behöver inget paket för det. Varje format skapas en gång här och återanvänds.

// Klockslag, t.ex. "19:10".
const timeFormat = new Intl.DateTimeFormat('sv-SE', { hour: '2-digit', minute: '2-digit', timeZone: TIME_ZONE })

// Dag och månad, t.ex. "8 dec.".
const dateFormat = new Intl.DateTimeFormat('sv-SE', { day: 'numeric', month: 'short', timeZone: TIME_ZONE })

// Hela datumet, t.ex. "2026-12-09". Används bara för att jämföra om två tider är samma dag.
const dayFormat = new Intl.DateTimeFormat('sv-SE', { dateStyle: 'short', timeZone: TIME_ZONE })

// Klockslaget för en tid från API:t, i svensk tid: "19:10".
export function formatTime(isoUtc: string): string {
  return timeFormat.format(new Date(isoUtc))
}

// Dag och månad för en tid från API:t, i svensk tid: "8 dec".
export function formatDate(isoUtc: string): string {
  // Webbläsaren skriver månaden med punkt ("dec."). Punkten tas bort för att matcha wireframen.
  return dateFormat.format(new Date(isoUtc)).replace('.', '')
}

// Dag, månad och år, t.ex. "12 nov. 2025". Används i arkivet, där träffarna kan vara mer än ett år gamla.
const fullDateFormat = new Intl.DateTimeFormat('sv-SE', { day: 'numeric', month: 'short', year: 'numeric', timeZone: TIME_ZONE })

// Dag, månad och år för en tid från API:t, i svensk tid: "12 nov 2025".
export function formatFullDate(isoUtc: string): string {
  return fullDateFormat.format(new Date(isoUtc)).replace('.', '')
}

// Sant om tiden från API:t är samma dag som "now", räknat i svensk tid.
// "now" går att skicka in för att funktionen ska kunna provas med en fast tid. Utan den används klockan.
export function isSameDay(isoUtc: string, now: Date = new Date()): boolean {
  return dayFormat.format(new Date(isoUtc)) === dayFormat.format(now)
}

// När något hände, så kort som möjligt: bara klockslaget om det var i dag, annars med datum.
// "19:10" eller "8 dec 19:10".
export function formatWhen(isoUtc: string, now: Date = new Date()): string {
  return isSameDay(isoUtc, now) ? formatTime(isoUtc) : `${formatDate(isoUtc)} ${formatTime(isoUtc)}`
}
