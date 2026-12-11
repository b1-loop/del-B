// Små funktioner för avsnittet "Mätvärden" på mönstersidan. De ligger här och inte i komponenten,
// så att de går att prova var för sig utan att rita något.

// Månadernas namn på svenska. De står utskrivna i stället för att hämtas från webbläsaren,
// så att texten blir densamma på alla datorer och i testerna.
const monthNames = [
  'januari',
  'februari',
  'mars',
  'april',
  'maj',
  'juni',
  'juli',
  'augusti',
  'september',
  'oktober',
  'november',
  'december',
]

// Rubriken för en månad, t.ex. "december 2026". "month" är 1–12, som API:t lämnar den.
export function monthLabel(year: number, month: number): string {
  // Listan börjar på 0, så januari (1) ligger på plats 0. Ett tal utanför 1–12 visas som det är i stället för att krascha.
  const name = monthNames[month - 1] ?? `månad ${month}`

  return `${name} ${year}`
}

// Hur mätvärdet för överlämningar står sig mot målet.
// 'none': det finns inget att räkna på än. 'reached': målet nås. 'missed': målet nås inte.
export type TargetVerdict = 'none' | 'reached' | 'missed'

// Jämför andelen med målet. Exakt på målet räknas som nått, eftersom målet är "minst 90 %".
export function targetVerdict(percent: number | null, targetPercent: number): TargetVerdict {
  if (percent === null) {
    return 'none'
  }

  return percent >= targetPercent ? 'reached' : 'missed'
}