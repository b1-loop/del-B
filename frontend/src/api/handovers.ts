import { api } from './client.ts'
import type { IssueSeverity, IssueStatus } from './issues.ts'

// Anropen som gäller skift och överlämning, och typerna för deras svar.
// Typerna speglar backendens OngoingShift, HandoverCreatedResponse och HandoverDetails. Ändras de där ska de ändras här.

// Skiftledarens pågående skift, från GET /api/me/shift.
export type OngoingShift = {
  // Skiftets id. Det står i adressen när skiftet lämnas över.
  id: number
  // Arbetsplatsen som skiftet hör till. Det är dess öppna problem som följer med.
  workplaceId: number
  // När skiftet börjar och slutar, som text i UTC.
  startsAt: string
  endsAt: string
  // Sant om skiftet redan är överlämnat. Ett skift lämnas över en gång.
  isHandedOver: boolean
}

// Svaret när ett skift har lämnats över: den nya överlämningens id.
export type HandoverCreated = {
  id: number
}

// Hämtar den inloggade skiftledarens pågående skift. Adressen har inget id:
// API:t slår upp skiftet utifrån vem som är inloggad.
// Svaret är null om skiftledaren inte har något skift just nu. Det är inget fel (API:t svarar 204).
// Ger 403 (ett ApiError) för alla andra roller än skiftledare.
export async function getMyShift(): Promise<OngoingShift | null> {
  // Vid 204 lämnar api() tillbaka undefined. "?? null" gör om det till null,
  // så att resten av appen bara har ett värde som betyder "inget skift".
  const shift = await api<OngoingShift | undefined>('/me/shift')
  return shift ?? null
}

// Lämnar över ett skift till nästa (US-2.1).
// Bara kommentaren skickas. Vilka problem som följer med går inte att påverka härifrån:
// API:t tar alltid med alla öppna problem på arbetsplatsen (KF-7). Vem som lämnar över
// och när bestämmer API:t också, ur token och serverns klocka.
// Ger 400 (ett ApiError) om kommentaren saknas, om skiftet inte pågår eller om det redan är överlämnat,
// och 403 om skiftet inte är användarens eget.
export function handOver(shiftId: number, comment: string): Promise<HandoverCreated> {
  return api<HandoverCreated>(`/shifts/${shiftId}/handover`, { method: 'POST', body: { comment } })
}

// Ett problem som följde med i en överlämning. Vilka problem som står här är en ögonblicksbild från
// överlämningen, men statusen är den som gäller nu.
export type HandoverIssue = {
  id: number
  location: string
  categoryName: string
  isRecurring: boolean
  severity: IssueSeverity
  status: IssueStatus
}

// En överlämning, så som den visas både för den som ska kvittera och för den som lämnade över.
export type HandoverDetails = {
  // Överlämningens id. Det står i adressen när den kvitteras.
  id: number
  handedOverByName: string
  // När överlämningen gjordes, som text i UTC.
  handedOverAt: string
  comment: string
  // Vem som kvitterade och när. Båda är null tills någon har kvitterat.
  acknowledgedByName: string | null
  acknowledgedAt: string | null
  // Sant om överlämningen inte är kvitterad efter 30 minuter (US-2.3). API:t avgör det med sin egen klocka.
  isOverdue: boolean
  issues: HandoverIssue[]
}

// Hämtar överlämningarna som väntar på att jag ska kvittera dem, äldst först (US-2.2).
// Adressen har inget id: API:t avgör vilka som är riktade till den som är inloggad.
// Ger 403 (ett ApiError) för alla andra roller än skiftledare.
export function getPendingHandovers(): Promise<HandoverDetails[]> {
  return api<HandoverDetails[]>('/handovers/pending')
}

// Hämtar mina egna senaste överlämningar, nyast först, med vem som kvitterade och när (US-2.2).
// Ger 403 (ett ApiError) för alla andra roller än skiftledare.
export function getSentHandovers(): Promise<HandoverDetails[]> {
  return api<HandoverDetails[]>('/handovers/sent')
}

// Kvitterar en överlämning (US-2.2). Inget skickas med: vem som kvitterar och när bestämmer API:t,
// ur token och serverns klocka.
// Ger 400 (ett ApiError) om överlämningen redan är kvitterad, och 403 om den inte är riktad till mig.
// Svaret har inget innehåll (204), därför Promise<void>.
export function acknowledgeHandover(handoverId: number): Promise<void> {
  return api<void>(`/handovers/${handoverId}/acknowledge`, { method: 'POST' })
}