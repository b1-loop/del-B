import { useEffect, useState } from 'react'
import type { FormEvent } from 'react'
import { Link, Navigate } from 'react-router'
import { ApiError } from '../api/client.ts'
import { sendPassengerMessage } from '../api/messages.ts'
import type { MessageDuration, SentMessage } from '../api/messages.ts'
import { getWorkplace } from '../api/workplaces.ts'
import type { WorkplaceOverview } from '../api/workplaces.ts'
import { useAuth } from '../auth/AuthContext.ts'
import { ErrorMessage } from '../components/ErrorMessage.tsx'
import { Loading } from '../components/Loading.tsx'
import { counterText, durationChoices, MAX_MESSAGE_LENGTH } from '../utils/message.ts'
import { formatWhen } from '../utils/time.ts'
import { describeWorkplace } from '../utils/workplace.ts'
import { ActiveMessages } from './ActiveMessages.tsx'

// Sidan på adressen /meddelande (US-4.1, wireframe V7): skiftledaren skickar ett kort meddelande
// till passagerarna på fartygets pågående avgång.
// Alla andra än skiftledare skickas till startsidan. Det är för att inte visa ett formulär som ändå
// inte går att skicka. Själva spärren sitter i API:t, som svarar 403 (MB-5).
export function MessagePage() {
  const { state } = useAuth()

  if (state.status !== 'loggedIn' || state.user.role !== 'ShiftLeader' || state.user.workplaceId === null) {
    return <Navigate to="/" replace />
  }

  return <MessageForm workplaceId={state.user.workplaceId} />
}

// Det som formuläret behöver innan det kan visas: arbetsplatsen med sin pågående avgång,
// och klockslaget då den hämtades. Tidsvalen räknas från det klockslaget.
type LoadState =
  | { status: 'loading' }
  | { status: 'error'; message: string }
  | { status: 'ready'; workplace: WorkplaceOverview; loadedAt: Date }

// Själva formuläret. Det ligger i en egen komponent eftersom hooks inte får anropas efter en tidig "return".
function MessageForm({ workplaceId }: { workplaceId: number }) {
  const { logout } = useAuth()

  const [load, setLoad] = useState<LoadState>({ status: 'loading' })
  const [attempt, setAttempt] = useState(0)

  // Det användaren har fyllt i. Tom text i tidsvalet betyder "det första valet i listan".
  const [text, setText] = useState('')
  const [visibleFor, setVisibleFor] = useState<MessageDuration | ''>('')

  // Sant medan meddelandet skickas. Knappen är då låst, så att ett dubbeltryck inte ger två meddelanden.
  const [isSending, setIsSending] = useState(false)

  // Felet från API:t, t.ex. "Skriv ett meddelande.".
  const [formError, setFormError] = useState<string | null>(null)

  // Kvittot för det senast skickade meddelandet. null betyder att inget har skickats än.
  const [sent, setSent] = useState<SentMessage | null>(null)

  // Räknas upp varje gång ett meddelande har skickats. Listan under formuläret hämtas då om.
  const [sentCount, setSentCount] = useState(0)

  // Hämtar arbetsplatsen när sidan visas. Samma mönster som i formuläret "Logga problem".
  useEffect(() => {
    let cancelled = false

    getWorkplace(workplaceId)
      .then((workplace) => {
        if (!cancelled) setLoad({ status: 'ready', workplace, loadedAt: new Date() })
      })
      .catch((caught: unknown) => {
        if (cancelled) return

        if (caught instanceof ApiError && caught.status === 401) {
          logout()
          return
        }

        const message = caught instanceof ApiError ? caught.message : 'Något gick fel. Försök igen om en stund.'
        setLoad({ status: 'error', message })
      })

    return () => {
      cancelled = true
    }
  }, [workplaceId, attempt, logout])

  function retry() {
    setLoad({ status: 'loading' })
    setAttempt((current) => current + 1)
  }

  // Skickar meddelandet. Formuläret kontrollerar inte själv att texten är ifylld: det skickar det som står där,
  // och API:t svarar med vad som är fel. Reglerna finns då på ett enda ställe.
  async function send(departureId: number, duration: MessageDuration) {
    setFormError(null)
    setSent(null)
    setIsSending(true)

    try {
      const receipt = await sendPassengerMessage(departureId, text, duration)

      // Skickat. Fältet töms, så att samma text inte skickas en gång till av misstag.
      setSent(receipt)
      setText('')
      setSentCount((current) => current + 1)
    } catch (caught) {
      if (caught instanceof ApiError && caught.status === 401) {
        logout()
        return
      }

      // Det användaren har skrivit ligger kvar i fältet, så att inget behöver skrivas om.
      setFormError(caught instanceof ApiError ? caught.message : 'Något gick fel. Försök igen om en stund.')
    } finally {
      setIsSending(false)
    }
  }

  const departure = load.status === 'ready' ? load.workplace.ongoingDeparture : null
  const choices = load.status === 'ready' && departure ? durationChoices(load.loadedAt, departure.arrivesAt) : []

  // Det valda tidsvalet. Har användaren inte valt något gäller det första i listan.
  const chosen = visibleFor === '' ? choices[0]?.value : visibleFor

  // Körs när formuläret skickas, med knappen eller med Enter.
  function handleSubmit(event: FormEvent) {
    // Hindrar webbläsaren från att ladda om sidan, som den annars gör när ett formulär skickas.
    event.preventDefault()

    if (departure && chosen) {
      void send(departure.id, chosen)
    }
  }

  return (
    <main className="screen">
      <Link className="back" to="/">
        ‹ Tillbaka
      </Link>

      {load.status === 'loading' && <Loading text="Hämtar avgången…" />}

      {load.status === 'error' && <ErrorMessage message={load.message} onRetry={retry} />}

      {load.status === 'ready' && (
        <>
          <div className="workplace">
            <h2>Meddelande till passagerare</h2>
            <small>
              {load.workplace.name} · {describeWorkplace(load.workplace)}
            </small>
          </div>

          {departure === null ? (
            // En terminal har ingen avgång, och ett fartyg i hamn har ingen som pågår.
            // Då finns inga passagerare ombord att skriva till, och API:t hade svarat nej.
            <p className="empty">Ingen avgång pågår just nu. Meddelanden kan bara skickas under en pågående avgång.</p>
          ) : (
            <>
              {/* noValidate stänger av webbläsarens egna felbubblor. Vi visar API:ts fel själva, på svenska. */}
              <form className="form" onSubmit={handleSubmit} noValidate>
                <label>
                  Meddelande
                  <textarea
                    value={text}
                    onChange={(event) => setText(event.target.value)}
                    placeholder="t.ex. Restaurangen stänger 21:00 ikväll."
                    rows={4}
                    maxLength={MAX_MESSAGE_LENGTH}
                    disabled={isSending}
                  />
                  {/* Räknaren från wireframen: "34 / 200 tecken". */}
                  <small className="counter">{counterText(text)}</small>
                </label>

                <label>
                  Visas till
                  <select value={chosen} onChange={(event) => setVisibleFor(event.target.value as MessageDuration)} disabled={isSending}>
                    {choices.map((choice) => (
                      <option key={choice.value} value={choice.value}>
                        {choice.label}
                      </option>
                    ))}
                  </select>
                </label>

                {formError && (
                  <div className="error" role="alert">
                    {formError}
                  </div>
                )}

                {/* Kvittot. role="status" gör att en skärmläsare läser upp det utan att avbryta användaren.
                    Tiden kommer från API:t och inte från listan ovan, så att den säkert är den som gäller. */}
                {sent && (
                  <p className="notice done" role="status">
                    <b>Meddelandet är skickat.</b> Passagerarna ser det till {formatWhen(sent.visibleUntil)}.
                  </p>
                )}

                <button className="btn" type="submit" disabled={isSending}>
                  {isSending ? 'Skickar…' : 'Skicka'}
                </button>

                {/* Länken från wireframen: avgångens publika sida, så som passagerarna ser den (US-4.2).
                    Den öppnas i en ny flik, så att det som står i formuläret ligger kvar.
                    rel="noreferrer" gör att den nya fliken inte får veta vilken sida länken kom ifrån. */}
                <a className="text-link" href={`/resa/${departure.publicCode}`} target="_blank" rel="noreferrer">
                  Se som passagerare
                </a>
              </form>

              {/* Det passagerarna ser just nu, med en knapp för att ta bort (US-4.3). */}
              <ActiveMessages departureId={departure.id} refreshKey={sentCount} />
            </>
          )}
        </>
      )}
    </main>
  )
}
