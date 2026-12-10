import { api } from './client.ts'

// Anropet som gäller en rutt, och typerna för dess svar (US-3.2).
// Typerna speglar backendens RoutePatterns. Ändras de där ska de ändras här.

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

// En rad i "Mest återkommande": en plats i en kategori på en arbetsplats, och hur många gånger den har loggats.
export type RecurringLocation = {
  location: string
  categoryName: string
  workplaceId: number
  workplaceName: string
  count: number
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
  // Platser som har loggats minst två gånger, flest först, högst fem.
  mostRecurring: RecurringLocation[]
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
