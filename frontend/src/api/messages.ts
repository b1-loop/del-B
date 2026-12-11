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
