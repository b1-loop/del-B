import { useEffect, useState } from 'react'
import type { FormEvent } from 'react'
import { Link } from 'react-router'
import { ApiError } from '../api/client.ts'
import {
  acknowledgeHandover,
  getMyShift,
  getPendingHandovers,
  getSentHandovers,
  handOver,
} from '../api/handovers.ts'
import type { HandoverDetails, OngoingShift } from '../api/handovers.ts'
import { getOpenIssues } from '../api/workplaces.ts'
import type { OpenIssue } from '../api/workplaces.ts'
import { useAuth } from '../auth/AuthContext.ts'
import { ErrorMessage } from '../components/ErrorMessage.tsx'
import { Loading } from '../components/Loading.tsx'
import { SeverityPill } from '../components/SeverityPill.tsx'
import { formatTime, formatWhen } from '../utils/time.ts'

// Samma tre lägen som i de andra vyerna: laddar, fel eller klar. Innehållet finns bara i läget "ready".
type ViewState =
  | { status: 'loading' }
  // "canRetry" är falskt när API:t har nekat åtkomst, eftersom svaret då blir detsamma varje gång.
  | { status: 'error'; message: string; canRetry: boolean }
  | {
      status: 'ready'
      // Mitt pågående skift. null om jag inte har något just nu. Det är inget fel.
      shift: OngoingShift | null
      // De öppna problemen på skiftets arbetsplats. Tom om jag inte har något skift eller redan har lämnat över.
      issues: OpenIssue[]
      // Överlämningar som väntar på att jag ska kvittera dem.
      pending: HandoverDetails[]
      // Mina egna senaste överlämningar.
      sent: HandoverDetails[]
    }

// Sidan på adressen /overlamning (US-2.1 och US-2.2, wireframe V5). Den har tre avsnitt:
// överlämningar som väntar på min kvittering, formuläret för att lämna över mitt skift,
// och mina egna överlämningar med besked om de är kvitterade.
// Vem som helst som är inloggad kan skriva adressen. Det är inget problem: API:t svarar 403
// för alla andra roller än skiftledare, och då visas bara felmeddelandet.
export function HandoverPage() {
  const { logout } = useAuth()
  const [state, setState] = useState<ViewState>({ status: 'loading' })

  // Ett tal som ökas när sidan ska hämtas igen. Det får useEffect nedan att köras om.
  const [attempt, setAttempt] = useState(0)

  // Hämtar allt sidan visar när den öppnas, och igen när "attempt" ändras.
  useEffect(() => {
    // Sätts till true om vyn försvinner innan svaret kommer. Då ska svaret inte användas.
    let cancelled = false

    async function load() {
      try {
        // De tre anropen beror inte på varandra, så de skickas samtidigt.
        const [shift, pending, sent] = await Promise.all([getMyShift(), getPendingHandovers(), getSentHandovers()])

        // Problemen hämtas efteråt, eftersom det är skiftet som säger vilken arbetsplats de ska hämtas för.
        // De behövs bara om det finns ett skift kvar att lämna över.
        const issues = shift !== null && !shift.isHandedOver ? await getOpenIssues(shift.workplaceId) : []

        if (!cancelled) setState({ status: 'ready', shift, issues, pending, sent })
      } catch (caught: unknown) {
        if (cancelled) return

        if (caught instanceof ApiError && caught.status === 401) {
          // Token har gått ut medan appen var öppen. Användaren loggas ut och kommer till inloggningen.
          logout()
          return
        }

        const message = caught instanceof ApiError ? caught.message : 'Något gick fel. Försök igen om en stund.'
        const canRetry = !(caught instanceof ApiError && caught.status === 403)
        setState({ status: 'error', message, canRetry })
      }
    }

    void load()

    return () => {
      cancelled = true
    }
  }, [attempt, logout])

  function retry() {
    setState({ status: 'loading' })
    setAttempt((current) => current + 1)
  }

  // Hämtar allt igen efter en överlämning eller en kvittering, utan att vyn byts till "Hämtar…" under tiden.
  function reload() {
    setAttempt((current) => current + 1)
  }

  return (
    <main className="screen">
      <Link className="back" to="/">
        ‹ Tillbaka
      </Link>

      {state.status === 'loading' && <Loading text="Hämtar överlämningar…" />}

      {state.status === 'error' && (
        <ErrorMessage message={state.message} onRetry={state.canRetry ? retry : undefined} />
      )}

      {state.status === 'ready' && (
        <>
          <div className="workplace">
            <h2>Överlämning</h2>
            {state.shift !== null && (
              <small>
                Ditt skift {formatTime(state.shift.startsAt)}–{formatTime(state.shift.endsAt)}
              </small>
            )}
          </div>

          {/* Avsnitt 1: det som väntar på mig står först, eftersom någon annan väntar på svaret. */}
          {state.pending.length > 0 && (
            <>
              <div className="sec">Väntar på din kvittering ({state.pending.length})</div>
              {state.pending.map((handover) => (
                <PendingHandover key={handover.id} handover={handover} />
              ))}
            </>
          )}

          {/* Avsnitt 2: lämna över mitt eget skift. */}
          <div className="sec">Lämna över ditt skift</div>
          {state.shift === null ? (
            <p className="empty">Du har inget pågående skift just nu. Ett skift lämnas över medan det pågår.</p>
          ) : state.shift.isHandedOver ? (
            // role="status" gör att en skärmläsare läser upp beskedet när det dyker upp.
            <p className="notice done" role="status">
              Skiftet är överlämnat till nästa skift. Alla öppna problem följde med.
            </p>
          ) : (
            <HandOverForm shift={state.shift} issues={state.issues} onHandedOver={reload} />
          )}

          {/* Avsnitt 3: mina egna överlämningar, och om de är kvitterade (US-2.2, andra kriteriet). */}
          {state.sent.length > 0 && (
            <>
              <div className="sec">Dina överlämningar</div>
              {state.sent.map((handover) => (
                <SentHandover key={handover.id} handover={handover} />
              ))}
            </>
          )}
        </>
      )}
    </main>
  )
}

// Listan över problemen som följde med i en överlämning. Varje rad länkar till problemets sida,
// så att mottagaren kan läsa mer eller kommentera innan hen kvitterar (UC-4, alternativt flöde 2a).
function HandoverIssues({ handover }: { handover: HandoverDetails }) {
  if (handover.issues.length === 0) {
    return <p className="empty">Inga öppna problem följde med.</p>
  }

  return (
    <ul className="handover-list">
      {handover.issues.map((issue) => (
        <li key={issue.id}>
          <Link to={`/problem/${issue.id}`}>
            {issue.location} – {issue.categoryName}
          </Link>{' '}
          <SeverityPill severity={issue.severity} />
          {issue.isRecurring && ' ↻'}
          {/* Problemet var öppet vid överlämningen men har stängts sedan dess. */}
          {issue.status !== 'Open' && ' (stängt sedan dess)'}
        </li>
      ))}
    </ul>
  )
}

// En överlämning som väntar på att jag ska kvittera den (US-2.2, första kriteriet).
// Efter kvitteringen står kortet kvar med en bekräftelse i stället för knappen, så att trycket får ett kvitto.
// Sidan hämtar därför inte listan igen: då hade kortet försvunnit, eftersom överlämningen inte längre väntar.
function PendingHandover({ handover }: { handover: HandoverDetails }) {
  const { logout } = useAuth()

  // Vad som har hänt med överlämningen medan kortet visas:
  // "waiting" = väntar på mig, "acknowledged" = jag har just kvitterat, "closed" = går inte att kvittera längre.
  const [outcome, setOutcome] = useState<'waiting' | 'acknowledged' | 'closed'>('waiting')

  // Sant medan anropet pågår. Då är knappen avstängd, så att kvitteringen inte skickas två gånger.
  const [isSaving, setIsSaving] = useState(false)

  // Felet från API:t, eller null när det inte finns något fel.
  const [error, setError] = useState<string | null>(null)

  async function handleAcknowledge() {
    setIsSaving(true)
    setError(null)

    try {
      // Inget skickas med utom överlämningens id. Vem som kvitterar och när bestämmer API:t.
      await acknowledgeHandover(handover.id)
      setOutcome('acknowledged')
    } catch (caught: unknown) {
      if (caught instanceof ApiError && caught.status === 401) {
        logout()
        return
      }

      setError(caught instanceof ApiError ? caught.message : 'Något gick fel. Försök igen om en stund.')

      // 400 betyder att någon annan redan har kvitterat, och 403 att överlämningen inte längre är till mig.
      // Svaret blir detsamma hur många gånger man trycker, så knappen tas bort. Felet står kvar i kortet
      // och förklarar varför. Vid andra fel, t.ex. att servern inte svarar, finns knappen kvar för ett nytt försök.
      if (caught instanceof ApiError && (caught.status === 400 || caught.status === 403)) {
        setOutcome('closed')
      }
    } finally {
      setIsSaving(false)
    }
  }

  return (
    <article className="handover-card">
      <small>
        Från {handover.handedOverByName} · {formatWhen(handover.handedOverAt)}
      </small>
      {/* Påminnelsen (US-2.3): märker ut den överlämning som har väntat för länge. Den försvinner när jag har kvitterat. */}
      {handover.isOverdue && outcome === 'waiting' && <p className="ack overdue">Har väntat i över 30 minuter</p>}
      <p className="description">{handover.comment}</p>
      <HandoverIssues handover={handover} />

      {error && (
        <div className="error" role="alert">
          {error}
        </div>
      )}

      {outcome === 'waiting' && (
        <button className="btn" type="button" disabled={isSaving} onClick={() => void handleAcknowledge()}>
          {isSaving ? 'Kvitterar…' : 'Kvittera'}
        </button>
      )}

      {/* role="status" gör att en skärmläsare läser upp bekräftelsen när den dyker upp. */}
      {outcome === 'acknowledged' && (
        <p className="ack done" role="status">
          ✓ Du har kvitterat överlämningen
        </p>
      )}
    </article>
  )
}

// En av mina egna överlämningar, med besked om den är kvitterad (US-2.2, andra kriteriet).
function SentHandover({ handover }: { handover: HandoverDetails }) {
  return (
    <article className="handover-card">
      <small>Överlämnad {formatWhen(handover.handedOverAt)}</small>
      <p className="description">{handover.comment}</p>
      <HandoverIssues handover={handover} />

      {/* Namnet och tiden finns bara när någon har kvitterat. Annars visas texten från wireframen. */}
      {handover.acknowledgedAt !== null ? (
        <p className="ack done">
          ✓ Kvitterad av {handover.acknowledgedByName} {formatWhen(handover.acknowledgedAt)}
        </p>
      ) : (
        <p className="ack waiting">Ej kvitterad</p>
      )}
    </article>
  )
}

// Formuläret för att lämna över mitt pågående skift (US-2.1): problemen som följer med, kommentaren och knappen.
// "onHandedOver" anropas när överlämningen är sparad.
function HandOverForm({
  shift,
  issues,
  onHandedOver,
}: {
  shift: OngoingShift
  issues: OpenIssue[]
  onHandedOver: () => void
}) {
  const { logout } = useAuth()

  // Det användaren har skrivit i kommentarsfältet.
  const [comment, setComment] = useState('')

  // Sant medan anropet pågår. Då är fältet och knappen avstängda, så att inget skickas två gånger.
  const [isSaving, setIsSaving] = useState(false)

  // Felet från API:t, t.ex. "Skriv en kommentar till nästa skift.", eller null när det inte finns något fel.
  const [error, setError] = useState<string | null>(null)

  // Formuläret skickas när användaren trycker på "Lämna över".
  async function handleSubmit(event: FormEvent) {
    // Hindrar webbläsaren från att ladda om sidan, som den annars gör när ett formulär skickas.
    event.preventDefault()
    setIsSaving(true)
    setError(null)

    try {
      // Bara kommentaren skickas. Listan med problem som visas här ovanför skickas inte med:
      // den är till för att läsas. API:t hämtar själv alla öppna problem när det sparar (KF-7).
      await handOver(shift.id, comment)
      onHandedOver()
    } catch (caught: unknown) {
      if (caught instanceof ApiError && caught.status === 401) {
        logout()
        return
      }

      // Det användaren har skrivit ligger kvar i fältet, så att inget behöver skrivas om.
      setError(caught instanceof ApiError ? caught.message : 'Något gick fel. Försök igen om en stund.')
    } finally {
      // "finally" körs oavsett om det gick bra eller inte, så knappen blir alltid tryckbar igen.
      setIsSaving(false)
    }
  }

  return (
    <>
      {issues.length === 0 ? (
        <p className="empty">Inga öppna problem. Du lämnar över med bara en kommentar.</p>
      ) : (
        <>
          <p className="empty">Följer med till nästa skift ({issues.length}):</p>
          {/* Listan har inga kryssrutor och inga knappar. Det finns inget att välja. */}
          <ul className="handover-list">
            {issues.map((issue) => (
              <li key={issue.id}>
                {issue.location} – {issue.categoryName} <SeverityPill severity={issue.severity} />
                {issue.isRecurring && ' ↻'}
              </li>
            ))}
          </ul>
          <p className="empty">Alla öppna problem följer med. Inget kan väljas bort.</p>
        </>
      )}

      <form className="form comment-form" onSubmit={handleSubmit} noValidate>
        <label>
          Kommentar till nästa skift
          <textarea
            value={comment}
            onChange={(event) => setComment(event.target.value)}
            placeholder="t.ex. Tekniker kommer 06:00"
            rows={3}
            maxLength={1000}
            disabled={isSaving}
            aria-invalid={error !== null}
          />
        </label>

        {error && (
          <div className="error" role="alert">
            {error}
          </div>
        )}

        <button className="btn" type="submit" disabled={isSaving}>
          {isSaving ? 'Lämnar över…' : 'Lämna över'}
        </button>
      </form>
    </>
  )
}
