import type { MessageDuration } from '../api/messages.ts'
import { formatWhen } from './time.ts'

// Rena funktioner till vyn "Meddelande" (US-4.1, wireframe V7). De ligger här och inte i komponenten
// för att kunna provas med fasta tider, utan webbläsare.

// Längsta tillåtna meddelande (KF-8). Samma värde som i backendens PassengerMessage.
// Fältet släpper inte in fler tecken, men det är bara en hjälp. Det är API:t som kontrollerar längden.
export const MAX_MESSAGE_LENGTH = 200

// Räknaren under textfältet, t.ex. "34 / 200 tecken".
export function counterText(text: string): string {
  return `${text.length} / ${MAX_MESSAGE_LENGTH} tecken`
}

// Ett val i listan "Visas till": värdet som skickas till API:t och texten som användaren ser.
export type DurationChoice = {
  value: MessageDuration
  label: string
}

// De fasta valen och hur många minuter de står för.
const fixedChoices: { value: MessageDuration; name: string; minutes: number }[] = [
  { value: 'ThirtyMinutes', name: '30 minuter', minutes: 30 },
  { value: 'OneHour', name: '1 timme', minutes: 60 },
  { value: 'TwoHours', name: '2 timmar', minutes: 120 },
]

// Valen som går att göra just nu, med klockslaget utskrivet: "1 timme (till 21:00)".
// Ett meddelande visas aldrig längre än till ankomsten. Ett val som går förbi ankomsten tas därför bort ur listan,
// eftersom "Till ankomst" ger samma resultat. Sist på resan kan "Till ankomst" vara det enda valet.
// Klockslagen är en förhandsvisning. Den riktiga tiden räknar API:t ut med sin egen klocka.
export function durationChoices(now: Date, arrivesAtIso: string): DurationChoice[] {
  const arrivesAt = new Date(arrivesAtIso).getTime()

  const choices: DurationChoice[] = fixedChoices
    // 60 000 millisekunder är en minut.
    .map((choice) => ({ choice, until: now.getTime() + choice.minutes * 60_000 }))
    .filter(({ until }) => until < arrivesAt)
    .map(({ choice, until }) => ({
      value: choice.value,
      label: `${choice.name} (till ${formatWhen(new Date(until).toISOString(), now)})`,
    }))

  choices.push({ value: 'UntilArrival', label: `Till ankomst (${formatWhen(arrivesAtIso, now)})` })

  return choices
}

// Raden under ett meddelande i skiftledarens lista: "Skickat 13:28 · visas till 15:04".
// "now" går att skicka in för att funktionen ska kunna provas med en fast tid.
export function messageTimes(message: { sentAt: string; visibleUntil: string }, now: Date = new Date()): string {
  return `Skickat ${formatWhen(message.sentAt, now)} · visas till ${formatWhen(message.visibleUntil, now)}`
}