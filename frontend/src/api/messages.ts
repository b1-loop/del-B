import { api } from './client.ts'

// Anropet som skickar ett meddelande till passagerarna, och typerna för det.
// Typerna speglar backendens SendPassengerMessageRequest, MessageDuration och SentPassengerMessage.
// Ändras de där ska de ändras här.

// De fyra valen för hur länge ett meddelande visas. Namnen är exakt de som API:t tar emot.
export type MessageDuration = 'ThirtyMinutes' | 'OneHour' | 'TwoHours' | 'UntilArrival'

// Kvittot när ett meddelande har sparats.
export type SentMessage = {
  id: number
  // Hur länge meddelandet visas, som text i UTC. Det är API:t som har räknat ut tiden.
  visibleUntil: string
  // Avgångens publika kod. Den används för länken till passagerarsidan när den sidan finns (US-4.2).
  publicCode: string
}

// Skickar ett meddelande till passagerarna på en avgång (US-4.1).
// Bara texten och tidsvalet skickas. Vem som skickar och när bestämmer API:t, ur token och serverns klocka.
// Ger 400 (ett ApiError) om texten är tom eller för lång, eller om avgången inte pågår,
// och 403 om användaren inte är skiftledare på avgångens fartyg.
export function sendPassengerMessage(departureId: number, text: string, visibleFor: MessageDuration): Promise<SentMessage> {
  return api<SentMessage>(`/departures/${departureId}/messages`, { method: 'POST', body: { text, visibleFor } })
}

// Det passagerarsidan visar. Speglar backendens PublicDepartureMessages och PublicMessage.
// Här finns inga id-nummer och inga namn: API:t lämnar inte ut dem (MB-4).
export type PublicMessage = {
  text: string
  // När meddelandet skickades, som text i UTC.
  sentAt: string
}

export type PublicDepartureMessages = {
  routeName: string
  // När fartyget avgick, som text i UTC.
  departsAt: string
  // De aktiva meddelandena, nyast först. API:t har redan sorterat dem och tagit bort de som har gått ut.
  messages: PublicMessage[]
}

// Hämtar de aktiva meddelandena för avgången med en viss publik kod (US-4.2). Kräver ingen inloggning.
// encodeURIComponent gör om tecken som / och ? i koden, så att en konstig adress inte kan peka om anropet
// till någon annan del av API:t.
// Ger 404 (ett ApiError) om koden inte finns, och 429 om samma avsändare har gjort för många anrop.
export function getPublicMessages(publicCode: string): Promise<PublicDepartureMessages> {
  return api<PublicDepartureMessages>(`/public/departures/${encodeURIComponent(publicCode)}/messages`, { anonymous: true })
}

// Ett aktivt meddelande så som skiftledaren ser det. Speglar backendens ActiveMessageItem.
// Till skillnad från PublicMessage har det id-numret, som behövs för att kunna ta bort det.
export type ActiveMessage = {
  id: number
  text: string
  // När meddelandet skickades och hur länge det visas, som text i UTC.
  sentAt: string
  visibleUntil: string
}

// Hämtar avgångens aktiva meddelanden, nyast först (US-4.3).
// Ger 403 (ett ApiError) för alla andra än skiftledare på avgångens fartyg.
export function getActiveMessages(departureId: number): Promise<ActiveMessage[]> {
  return api<ActiveMessage[]>(`/departures/${departureId}/messages`)
}

// Tar bort ett meddelande från passagerarsidan (US-4.3). API:t svarar 204, alltså utan innehåll,
// och därför är svaret "void": det finns inget att lämna tillbaka.
// Ger 403 (ett ApiError) för alla andra än skiftledare på meddelandets fartyg.
export function removeMessage(messageId: number): Promise<void> {
  return api<void>(`/messages/${messageId}`, { method: 'DELETE' })
}