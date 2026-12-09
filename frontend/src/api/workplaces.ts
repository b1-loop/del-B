import { api } from './client.ts'

// Anropen som gäller arbetsplatsen och dess problem, och typerna för deras svar.
// Typerna speglar backendens WorkplaceOverview och OpenIssueItem. Ändras de där ska de ändras här.

// Fartyg eller terminal. Stavningen måste vara exakt som i backendens WorkplaceType.
export type WorkplaceType = 'Ship' | 'Terminal'

// En avgång som pågår just nu. Tiderna är text i UTC, t.ex. "2026-12-09T17:45:00Z".
// JSON har ingen egen typ för datum, så de kommer som text och görs om med new Date() där de visas.
export type OngoingDeparture = {
  id: number
  departsAt: string
  arrivesAt: string
}

// Svaret från GET /api/me/workplace: det som rubriken i startvyn visar.
export type WorkplaceOverview = {
  id: number
  name: string
  type: WorkplaceType
  routeName: string
  // null för en terminal, och för ett fartyg som ligger i hamn.
  ongoingDeparture: OngoingDeparture | null
}

// En rad i listan över öppna problem, från GET /api/workplaces/{id}/issues.
export type OpenIssue = {
  id: number
  location: string
  categoryName: string
  createdByName: string
  // När problemet loggades, som text i UTC.
  createdAt: string
  isRecurring: boolean
}

// Hämtar den inloggade användarens arbetsplats. Adressen har inget id: API:t läser arbetsplatsen ur token.
// Ger 403 (ett ApiError) för roller utan arbetsplats.
export function getMyWorkplace(): Promise<WorkplaceOverview> {
  return api<WorkplaceOverview>('/me/workplace')
}

// Hämtar de öppna problemen på en arbetsplats. API:t har redan sorterat dem: återkommande först, sedan äldst först.
// Ger 403 (ett ApiError) om arbetsplatsen inte är användarens egen. Det är API:t som avgör det, inte den här koden.
// OpenIssue[] betyder "en lista av OpenIssue".
export function getOpenIssues(workplaceId: number): Promise<OpenIssue[]> {
  return api<OpenIssue[]>(`/workplaces/${workplaceId}/issues`)
}
