import { api } from './client.ts'
import type { IssueSeverity } from './issues.ts'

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
  // Koden i adressen till passagerarsidan, /resa/{kod}.
  publicCode: string
}

// Svaret från GET /api/workplaces/{id}: det som rubriken i vyn med öppna problem visar.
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
  // Låg, Medel eller Hög. Listan kommer redan sorterad från API:t, med Hög överst (US-1.4).
  severity: IssueSeverity
}

// En rad i ruttansvarigs lista över arbetsplatser, från GET /api/me/workplaces.
// Speglar backendens WorkplaceSummary.
export type WorkplaceSummary = {
  id: number
  name: string
  type: WorkplaceType
  // Rutten som arbetsplatsen ligger på. Id:t används för att öppna ruttens mönstervy (US-3.2).
  routeId: number
  routeName: string
  openIssueCount: number
}

// Hämtar översikten för en arbetsplats: namn, typ, rutt och pågående avgång.
// Ger 403 (ett ApiError) om användaren inte får se arbetsplatsen. Det är API:t som avgör det:
// personal och skiftledare får sin egen, ruttansvarig alla på sina rutter.
export function getWorkplace(workplaceId: number): Promise<WorkplaceOverview> {
  return api<WorkplaceOverview>(`/workplaces/${workplaceId}`)
}

// Hämtar arbetsplatserna på den inloggade ruttansvarigas rutter. Adressen har inget id:
// API:t slår upp rutterna utifrån vem som är inloggad. Ger 403 (ett ApiError) för andra roller.
export function getManagedWorkplaces(): Promise<WorkplaceSummary[]> {
  return api<WorkplaceSummary[]>('/me/workplaces')
}

// Hämtar de öppna problemen på en arbetsplats. API:t har redan sorterat dem: återkommande först, sedan äldst först.
// Ger 403 (ett ApiError) om arbetsplatsen inte är användarens egen. Det är API:t som avgör det, inte den här koden.
// OpenIssue[] betyder "en lista av OpenIssue".
export function getOpenIssues(workplaceId: number): Promise<OpenIssue[]> {
  return api<OpenIssue[]>(`/workplaces/${workplaceId}/issues`)
}
