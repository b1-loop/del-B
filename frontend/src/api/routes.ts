import { api } from './client.ts'

// Anropen som gäller en rutt, och typerna för deras svar: mönstren (US-3.2) och mätvärdena från Del A:s tekniska plan.
// Typerna speglar backendens RoutePatterns och RouteMetrics. Ändras de där ska de ändras här.

// En arbetsplats på rutten, till filtret "Plats".
export type RouteWorkplace = {
  id: number
  name: string
}

// En stapel i "Per kategori".
export type CategoryCount = {
  categoryName: string
  count: number
}

// En rad i en arbetsplats lista: en plats i en kategori, och hur många gånger den har loggats under perioden.
export type RecurringLocation = {
  location: string
  categoryName: string
  count: number
}

// En arbetsplats med sina vanligaste återkommande problem, flest först och högst fem (S4).
// Listan är tom när arbetsplatsen inte har några återkommande problem under perioden.
export type WorkplaceRecurring = {
  workplaceId: number
  workplaceName: string
  locations: RecurringLocation[]
}

// Svaret från GET /api/routes/{id}/patterns.
export type RoutePatterns = {
  routeId: number
  routeName: string
  // Alla arbetsplatser på rutten, oavsett vilket filter som är valt.
  workplaces: RouteWorkplace[]
  // Antalet problem som loggades under perioden, efter filtret. Noll betyder det tomma läget.
  totalIssues: number
  // Flest först. Kategorier utan problem är inte med.
  perCategory: CategoryCount[]
  // En lista per arbetsplats på rutten, fartyg före terminaler. Är filtret satt till en arbetsplats finns bara den.
  recurringPerWorkplace: WorkplaceRecurring[]
}

// Hämtar mönstren för en rutt.
// "from" är periodens början som text i UTC, eller null för ingen gräns bakåt.
// "workplaceId" begränsar till en arbetsplats på rutten, eller null för hela rutten.
// Ger 403 (ett ApiError) för alla som inte är ruttansvariga för just den här rutten. Det är API:t som avgör det.
export function getRoutePatterns(routeId: number, from: string | null, workplaceId: number | null): Promise<RoutePatterns> {
  const params = new URLSearchParams()

  if (from !== null) params.set('from', from)
  if (workplaceId !== null) params.set('workplaceId', String(workplaceId))

  return api<RoutePatterns>(`/routes/${routeId}/patterns?${params.toString()}`)
}

// Mätvärde 1 för en månad: hur stor andel av månadens problem som var återkommande.
export type MonthlyRecurrence = {
  year: number
  // 1–12, i svensk tid.
  month: number
  // Alltid minst ett. En månad utan problem är inte med i listan.
  totalIssues: number
  recurringIssues: number
  // Andelen i hela procent.
  percent: number
}

// Mätvärde 2: hur stor andel av överlämningarna som kvitterades inom 30 minuter.
export type HandoverPunctuality = {
  // Överlämningarna som räknas: kvitterade, eller okvitterade som har haft sina 30 minuter på sig.
  counted: number
  inTime: number
  // null när det inte finns något att räkna på. "0 av 0" är inte samma sak som 0 %.
  percent: number | null
  // Okvitterade som är yngre än 30 minuter. De kan fortfarande hinna och räknas inte än.
  stillWithinTime: number
  // Målet från Del A, i procent.
  targetPercent: number
}

// Svaret från GET /api/routes/{id}/metrics.
export type RouteMetrics = {
  routeId: number
  routeName: string
  // Äldsta månaden först.
  recurringPerMonth: MonthlyRecurrence[]
  handovers: HandoverPunctuality
}

// Hämtar de två mätvärdena för en rutt, räknade på allt som finns sedan start.
// Ger 403 (ett ApiError) för alla som inte är ruttansvariga för just den här rutten. Det är API:t som avgör det.
export function getRouteMetrics(routeId: number): Promise<RouteMetrics> {
  return api<RouteMetrics>(`/routes/${routeId}/metrics`)
}
