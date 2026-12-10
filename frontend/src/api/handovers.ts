import { api } from './client.ts'

// Anropen som gäller skift och överlämning, och typerna för deras svar.
// Typerna speglar backendens OngoingShift och HandoverCreatedResponse. Ändras de där ska de ändras här.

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
