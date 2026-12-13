import { api, ApiError } from './client.ts'
import type { OpenIssue } from './workplaces.ts'

// Anropet som gäller ett enskilt problem, och typerna för dess svar.
// Typerna speglar backendens IssueDetails och IssueHistoryItem. Ändras de där ska de ändras här.

// Problemets status. Stavningen måste vara exakt som i backendens IssueStatus.
export type IssueStatus = 'Open' | 'Resolved' | 'CannotBeResolvedOnBoard'

// Problemets svårighetsgrad (S3). Stavningen måste vara exakt som i backendens IssueSeverity.
export type IssueSeverity = 'Low' | 'Medium' | 'High'

// Svårighetsgraden på svenska, för visning. Ordningen här är också ordningen i formulärets lista.
export const severityLabels: Record<IssueSeverity, string> = {
  Low: 'Låg',
  Medium: 'Medel',
  High: 'Hög',
}

// Vad som hände i en rad i historiken. Stavningen måste vara exakt som i backendens IssueEventType.
export type IssueEventType = 'Created' | 'Comment' | 'Closed' | 'Corrected'

// En rad i historiken: vem som gjorde vad och när.
export type IssueHistoryItem = {
  type: IssueEventType
  // Statusen som problemet fick genom händelsen. null för en vanlig kommentar.
  toStatus: IssueStatus | null
  // Kommentaren. null för händelsen "Created".
  comment: string | null
  userName: string
  // När det hände, som text i UTC.
  at: string
  // Det som stod förut, för en rättning (US-1.8, MB-7). Bara de fält som ändrades har ett värde.
  // För alla andra händelser är de fyra fälten null.
  previousCategoryName: string | null
  previousLocation: string | null
  previousSeverity: IssueSeverity | null
  previousDescription: string | null
}

// Svaret från GET /api/issues/{id}: ett problem med sin historik, äldsta händelsen först.
export type IssueDetails = {
  id: number
  // Arbetsplatsen som problemet hör till. Används för länken tillbaka till arbetsplatsens lista.
  workplaceId: number
  workplaceName: string
  location: string
  // Kategorins id. Formuläret "Rätta problem" behöver det för att ha rätt kategori vald från början.
  categoryId: number
  categoryName: string
  description: string
  status: IssueStatus
  severity: IssueSeverity
  isRecurring: boolean
  // Sant om den inloggade får rätta problemet just nu (US-1.8). Styr om knappen "Rätta" visas.
  // Det är API:t som har räknat ut svaret, och API:t kontrollerar igen när rättningen skickas (MB-7).
  canCorrect: boolean
  // Hur många gånger samma kategori och plats har loggats under de 30 dagarna fram till att problemet loggades,
  // problemet självt inräknat (US-3.1). Alltid 1 för ett problem som inte är återkommande.
  timesLogged: number
  createdByName: string
  // När problemet loggades, som text i UTC.
  createdAt: string
  // Problemets versionsnummer. Det ökas vid varje kommentar och när problemet stängs.
  // Den som stänger skickar tillbaka numret, så att API:t kan se om någon annan har ändrat problemet under tiden.
  version: number
  history: IssueHistoryItem[]
}

// De två sätten att stänga ett problem. "Open" är inte med: ett problem kan inte stängas som öppet.
// Exclude tar bort ett värde ur en typ, så listan följer med om IssueStatus ändras.
export type ClosingStatus = Exclude<IssueStatus, 'Open'>

// Statusen på svenska, för visning. Record<IssueStatus, string> betyder "en text för varje status",
// så TypeScript säger ifrån om en status läggs till utan att få en text här.
export const statusLabels: Record<IssueStatus, string> = {
  Open: 'Öppen',
  Resolved: 'Åtgärdad',
  CannotBeResolvedOnBoard: 'Kan inte åtgärdas ombord',
}

// Det formuläret "Logga problem" skickar in. Speglar backendens LogIssueRequest.
// Här finns varken arbetsplats, person, tid eller status. Dem bestämmer API:t:
// arbetsplatsen står i adressen, personen i token och tiden är serverns.
export type NewIssue = {
  // null så länge ingen kategori är vald. Då svarar API:t med felet "Välj en kategori."
  categoryId: number | null
  location: string
  description: string
  // null så länge ingen svårighetsgrad är vald. Inget är förvalt (S3), så då svarar API:t
  // med felet "Välj svårighetsgrad: Låg, Medel eller Hög."
  severity: IssueSeverity | null
  // Sant när användaren har sett varningen om att samma problem redan är öppet och valt "Spara ändå" (US-1.3).
  // Frågetecknet betyder att fältet får utelämnas. Då gäller false, och API:t gör kontrollen.
  confirmDuplicate?: boolean
}

// Svaret när ett problem har loggats: det nya problemets id.
export type IssueCreated = {
  id: number
}

// Loggar ett nytt problem på en arbetsplats (US-1.1).
// Ger 400 (ett ApiError med fieldErrors) om något fält saknas, med ett meddelande per fält,
// och 403 om användaren inte får logga på arbetsplatsen (MB-3).
// Ger 409 om samma kategori och plats redan är öppet på arbetsplatsen (US-1.3). Då har ingenting sparats.
// Det befintliga problemet går att läsa ur felet med getDuplicate nedan.
export function logIssue(workplaceId: number, issue: NewIssue): Promise<IssueCreated> {
  return api<IssueCreated>(`/workplaces/${workplaceId}/issues`, { method: 'POST', body: issue })
}

// Plockar ut det befintliga problemet ur felet från logIssue, om felet är en dubblettvarning (US-1.3).
// Svarar null för alla andra fel. API:t skickar problemet i fältet "existingIssue" i ett 409-svar,
// i samma form som en rad i listan över öppna problem.
export function getDuplicate(error: unknown): OpenIssue | null {
  if (!(error instanceof ApiError) || error.status !== 409) {
    return null
  }

  // Fältet är "unknown", så det kontrolleras innan det används: det ska vara ett objekt med ett id som är ett tal.
  // Ett 409 utan fältet, eller med något oväntat i det, behandlas som ett vanligt fel.
  const existing = error.body.existingIssue
  if (typeof existing !== 'object' || existing === null || typeof (existing as OpenIssue).id !== 'number') {
    return null
  }

  return existing as OpenIssue
}

// En träff i arkivet, från GET /api/issues/search. Speglar backendens ClosedIssueItem.
export type ClosedIssue = {
  id: number
  location: string
  categoryName: string
  // Åtgärdad eller Kan inte åtgärdas ombord. Aldrig Öppen: öppna problem finns inte i arkivet.
  status: ClosingStatus
  // När problemet stängdes, som text i UTC.
  closedAt: string
  closedByName: string
  // Kommentaren som skrevs när problemet stängdes, alltså vad som gjordes.
  closingComment: string
}

// Det högsta antalet träffar som API:t lämnar. Samma värde som backendens IssueService.MaxSearchResults.
// Sidan använder det för att kunna säga till när det kan finnas fler träffar än de som visas.
export const MAX_SEARCH_RESULTS = 50

// Söker bland de stängda problemen på en arbetsplats, senast stängda först (US-3.3).
// "query" är söktexten: varje ord ska finnas i platsen eller i kategorins namn. Tom text ger allt i perioden.
// "from" är periodens början som text i UTC, eller null för ingen gräns bakåt.
// Ger 403 (ett ApiError) om användaren inte får se arbetsplatsen, och 400 om söktexten är för lång.
export function searchClosedIssues(workplaceId: number, query: string, from: string | null): Promise<ClosedIssue[]> {
  // URLSearchParams bygger det som står efter frågetecknet i en adress, och gör om tecken som mellanslag,
  // % och Ö så att de kan skickas. Vi behöver alltså inte göra det för hand.
  const params = new URLSearchParams({ workplaceId: String(workplaceId) })

  if (query.trim() !== '') params.set('q', query)
  if (from !== null) params.set('from', from)

  return api<ClosedIssue[]>(`/issues/search?${params.toString()}`)
}

// Lägger till en kommentar på ett öppet problem (US-1.5).
// Bara texten skickas. Vem som skrev och när bestämmer API:t, ur token och serverns klocka.
// Ger 400 (ett ApiError) om kommentaren är tom eller problemet är stängt, och 403 om användaren
// inte får kommentera problemet (MB-3). Svaret har inget innehåll (204), därför Promise<void>.
export function addComment(issueId: number, comment: string): Promise<void> {
  return api<void>(`/issues/${issueId}/comments`, { method: 'POST', body: { comment } })
}

// Stänger ett problem som Åtgärdad eller Kan inte åtgärdas ombord (US-1.6).
// "version" är versionen av problemet som användaren tittade på.
// Ger 400 (ett ApiError) om kommentaren saknas, 403 om användaren inte är skiftledare på problemets
// arbetsplats (MB-1), och 409 om någon annan har ändrat problemet sedan det hämtades.
export function closeIssue(issueId: number, status: ClosingStatus, comment: string, version: number): Promise<void> {
  return api<void>(`/issues/${issueId}/close`, { method: 'POST', body: { status, comment, version } })
}

// Det formuläret "Rätta problem" skickar in. Speglar backendens CorrectIssueRequest.
// Alla fyra fälten skickas alltid, också de som inte ändrades. API:t räknar ut vad som är nytt.
export type IssueCorrection = {
  categoryId: number | null
  location: string
  description: string
  severity: IssueSeverity | null
  // Versionen av problemet som användaren tittade på.
  version: number
}

// Rättar kategori, plats, svårighetsgrad och beskrivning på ett öppet problem (US-1.8).
// Ger 400 (ett ApiError med fieldErrors) om ett fält har tömts, 403 om användaren inte får rätta problemet (MB-7),
// och 409 om någon annan har ändrat problemet sedan det hämtades. Svaret har inget innehåll (204).
export function correctIssue(issueId: number, correction: IssueCorrection): Promise<void> {
  return api<void>(`/issues/${issueId}`, { method: 'PUT', body: correction })
}

// Hämtar ett problem med sin historik.
// Ger 403 (ett ApiError) om problemet hör till en arbetsplats som användaren inte får se,
// och samma 403 om problemet inte finns. Det är API:t som avgör det, inte den här koden (MB-3).
export function getIssue(issueId: number): Promise<IssueDetails> {
  return api<IssueDetails>(`/issues/${issueId}`)
}
