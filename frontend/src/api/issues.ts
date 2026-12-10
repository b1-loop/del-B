import { api } from './client.ts'

// Anropet som gäller ett enskilt problem, och typerna för dess svar.
// Typerna speglar backendens IssueDetails och IssueHistoryItem. Ändras de där ska de ändras här.

// Problemets status. Stavningen måste vara exakt som i backendens IssueStatus.
export type IssueStatus = 'Open' | 'Resolved' | 'CannotBeResolvedOnBoard'

// Vad som hände i en rad i historiken. Stavningen måste vara exakt som i backendens IssueEventType.
export type IssueEventType = 'Created' | 'Comment' | 'Closed'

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
}

// Svaret från GET /api/issues/{id}: ett problem med sin historik, äldsta händelsen först.
export type IssueDetails = {
  id: number
  // Arbetsplatsen som problemet hör till. Används för länken tillbaka till arbetsplatsens lista.
  workplaceId: number
  workplaceName: string
  location: string
  categoryName: string
  description: string
  status: IssueStatus
  isRecurring: boolean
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
}

// Svaret när ett problem har loggats: det nya problemets id.
export type IssueCreated = {
  id: number
}

// Loggar ett nytt problem på en arbetsplats (US-1.1).
// Ger 400 (ett ApiError med fieldErrors) om något fält saknas, med ett meddelande per fält,
// och 403 om användaren inte får logga på arbetsplatsen (MB-3).
export function logIssue(workplaceId: number, issue: NewIssue): Promise<IssueCreated> {
  return api<IssueCreated>(`/workplaces/${workplaceId}/issues`, { method: 'POST', body: issue })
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

// Hämtar ett problem med sin historik.
// Ger 403 (ett ApiError) om problemet hör till en arbetsplats som användaren inte får se,
// och samma 403 om problemet inte finns. Det är API:t som avgör det, inte den här koden (MB-3).
export function getIssue(issueId: number): Promise<IssueDetails> {
  return api<IssueDetails>(`/issues/${issueId}`)
}
