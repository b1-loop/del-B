import { useEffect, useState } from 'react'
import type { FormEvent } from 'react'
import { Link } from 'react-router'
import { ApiError } from '../api/client.ts'
import { getMyShift, handOver } from '../api/handovers.ts'
import type { OngoingShift } from '../api/handovers.ts'
import { getOpenIssues } from '../api/workplaces.ts'
import type { OpenIssue } from '../api/workplaces.ts'
import { useAuth } from '../auth/AuthContext.ts'
import { ErrorMessage } from '../components/ErrorMessage.tsx'
import { Loading } from '../components/Loading.tsx'
import { formatTime } from '../utils/time.ts'

// Lägena som vyn kan vara i. Utöver de tre vanliga (laddar, fel, klar) finns "noShift":
// skiftledaren har inget pågående skift. Det är inget fel, så det får en egen text och ingen röd ruta.
type ViewState =
  | { status: 'loading' }
  // "canRetry" är falskt när API:t har nekat åtkomst, eftersom svaret då blir detsamma varje gång.
  | { status: 'error'; message: string; canRetry: boolean }
  | { status: 'noShift' }
  | { status: 'ready'; shift: OngoingShift; issues: OpenIssue[] }

// Sidan på adressen /overlamning (US-2.1, wireframe V5). Skiftledaren ser de öppna problemen
// som följer med till nästa skift, skriver en kommentar och lämnar över.
// Vem som helst som är inloggad kan skriva adressen. Det är inget problem: API:t svarar 403
// för alla andra roller än skiftledare, och då visas bara felmeddelandet.
export function HandoverPage() {
  const { logout } = useAuth()
  const [state, setState] = useState<ViewState>({ status: 'loading' })

  // Ett tal som ökas när skiftet ska hämtas igen. Det får useEffect nedan att köras om.
  const [attempt, setAttempt] = useState(0)

  // Hämtar skiftet och problemen när vyn visas, och igen när "attempt" ändras.
  useEffect(() => {
    // Sätts till true om vyn försvinner innan svaret kommer. Då ska svaret inte användas.
    let cancelled = false

    // De två anropen görs efter varandra och inte samtidigt: det är skiftet som säger
    // vilken arbetsplats problemen ska hämtas för.
    async function load() {
      try {
        const shift = await getMyShift()
        if (cancelled) return

        if (shift === null) {
          setState({ status: 'noShift' })
          return
        }

        const issues = await getOpenIssues(shift.workplaceId)
        if (!cancelled) setState({ status: 'ready', shift, issues })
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

  // Hämtar skiftet igen efter en överlämning, utan att vyn byts till "Hämtar…" under tiden.
  // Det nya svaret har isHandedOver satt, och då visar vyn att skiftet är överlämnat.
  function reload() {
    setAttempt((current) => current + 1)
  }

  return (
    <main className="screen">
      <Link className="back" to="/">
        ‹ Tillbaka
      </Link>

      {state.status === 'loading' && <Loading text="Hämtar ditt skift…" />}

      {state.status === 'error' && (
        <ErrorMessage message={state.message} onRetry={state.canRetry ? retry : undefined} />
      )}

      {state.status === 'noShift' && (
        <>
          <div className="workplace">
            <h2>Överlämning</h2>
          </div>
          <p className="empty">Du har inget pågående skift just nu. Ett skift lämnas över medan det pågår.</p>
        </>
      )}

      {state.status === 'ready' && <HandoverContent shift={state.shift} issues={state.issues} onHandedOver={reload} />}
    </main>
  )
}

// Innehållet när skiftet är hämtat: rubriken, och sedan antingen formuläret eller beskedet att skiftet är överlämnat.
// "onHandedOver" är en funktion som vyn ovanför skickar in. Den anropas när överlämningen är sparad.
function HandoverContent({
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
      {/* Rubriken: vad sidan gör, och vilket skift det gäller. */}
      <div className="workplace">
        <h2>Överlämning</h2>
        <small>
          Ditt skift {formatTime(shift.startsAt)}–{formatTime(shift.endsAt)}
        </small>
      </div>

      {shift.isHandedOver ? (
        // Skiftet är redan överlämnat. Formuläret visas inte, eftersom ett skift lämnas över en gång.
        // role="status" gör att en skärmläsare läser upp beskedet när det dyker upp.
        <p className="notice done" role="status">
          Skiftet är överlämnat till nästa skift. Alla öppna problem följde med.
        </p>
      ) : (
        <>
          <div className="sec">Följer med till nästa skift ({issues.length})</div>

          {issues.length === 0 ? (
            <p className="empty">Inga öppna problem. Du lämnar över med bara en kommentar.</p>
          ) : (
            <>
              {/* Listan har inga kryssrutor och inga knappar. Det finns inget att välja. */}
              <ul className="handover-list">
                {issues.map((issue) => (
                  <li key={issue.id}>
                    {issue.location} – {issue.categoryName}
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
      )}
    </>
  )
}
