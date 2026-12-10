import { useEffect, useState } from 'react'
import type { FormEvent } from 'react'
import { Link, Navigate, useParams } from 'react-router'
import { ApiError } from '../api/client.ts'
import { addComment, getIssue, statusLabels } from '../api/issues.ts'
import type { IssueDetails, IssueHistoryItem } from '../api/issues.ts'
import { useAuth } from '../auth/AuthContext.ts'
import { ErrorMessage } from '../components/ErrorMessage.tsx'
import { Loading } from '../components/Loading.tsx'
import { formatWhen } from '../utils/time.ts'

// Samma tre lägen som i de andra vyerna: laddar, fel eller klar. Problemet finns bara i läget "ready".
type ViewState =
  | { status: 'loading' }
  // "canRetry" är falskt när API:t har nekat åtkomst, eftersom svaret då blir detsamma varje gång.
  | { status: 'error'; message: string; canRetry: boolean }
  | { status: 'ready'; issue: IssueDetails }

// Sidan på adressen /problem/:id. Den visar ett problem med beskrivning och historik (wireframe V4).
// Vem som helst som är inloggad kan skriva vilken siffra som helst i adressen. Det är inget problem:
// API:t svarar 403 för ett problem användaren inte får se, och då visas bara felmeddelandet (MB-3).
// Under historiken finns ett fält för att kommentera (US-1.5). Knapparna för att stänga kommer med US-1.6.
export function IssuePage() {
  // useParams läser parametrarna i adressen. Värdet är alltid text, eller saknas.
  const { id } = useParams()
  const issueId = Number(id)

  // En adress som inte innehåller ett positivt heltal kan inte vara ett problem. Då skickas användaren till startsidan.
  if (!Number.isInteger(issueId) || issueId <= 0) {
    return <Navigate to="/" replace />
  }

  // "key" gör att React bygger upp vyn på nytt om id i adressen byts,
  // så att förra problemet inte blinkar förbi medan det nya hämtas.
  return <IssueView key={issueId} issueId={issueId} />
}

// Själva vyn. Den ligger i en egen komponent eftersom hooks (useState, useEffect) inte får anropas
// efter en tidig "return", och IssuePage ovanför lämnar tidigt när adressen är ogiltig.
function IssueView({ issueId }: { issueId: number }) {
  const { state: auth, logout } = useAuth()
  const [state, setState] = useState<ViewState>({ status: 'loading' })

  // Ett tal som ökas när användaren trycker på "Försök igen". Det får useEffect nedan att köras om.
  const [attempt, setAttempt] = useState(0)

  // Hämtar problemet när vyn visas, och igen när "attempt" ändras. Samma mönster som i OpenIssues.
  useEffect(() => {
    let cancelled = false

    getIssue(issueId)
      .then((issue) => {
        if (!cancelled) setState({ status: 'ready', issue })
      })
      .catch((caught: unknown) => {
        if (cancelled) return

        if (caught instanceof ApiError && caught.status === 401) {
          // Token har gått ut medan appen var öppen. Användaren loggas ut och kommer till inloggningen.
          logout()
          return
        }

        const message = caught instanceof ApiError ? caught.message : 'Något gick fel. Försök igen om en stund.'
        const canRetry = !(caught instanceof ApiError && caught.status === 403)
        setState({ status: 'error', message, canRetry })
      })

    return () => {
      cancelled = true
    }
  }, [issueId, attempt, logout])

  function retry() {
    setState({ status: 'loading' })
    setAttempt((current) => current + 1)
  }

  // Hämtar problemet igen efter att en kommentar har sparats, så att den nya raden syns i historiken.
  // Till skillnad från retry() byts vyn inte till "Hämtar…": det gamla innehållet står kvar tills det nya har kommit.
  function reload() {
    setAttempt((current) => current + 1)
  }

  // Ska kommentarsfältet visas? Bara för personal och skiftledare, på deras egen arbetsplats, och bara
  // för ett öppet problem. Det här är samma regel som API:t har, men här är den bara till för att inte visa
  // ett fält som ändå skulle ge nej. Den som går runt appen möter fortfarande API:ts kontroll (MB-3).
  const canComment =
    auth.status === 'loggedIn' &&
    state.status === 'ready' &&
    (auth.user.role === 'Staff' || auth.user.role === 'ShiftLeader') &&
    auth.user.workplaceId === state.issue.workplaceId &&
    state.issue.status === 'Open'

  // Vart "Tillbaka" leder. Personal och skiftledare har listan på startsidan.
  // Ruttansvarig kom från en arbetsplats lista och ska tillbaka dit. Vilken arbetsplats det var
  // vet vi först när problemet har hämtats. Innan dess, och vid fel, leder länken till startsidan.
  const hasOwnWorkplace = auth.status === 'loggedIn' && auth.user.workplaceId !== null
  const backTo = state.status === 'ready' && !hasOwnWorkplace ? `/arbetsplatser/${state.issue.workplaceId}` : '/'

  return (
    <main className="screen">
      <Link className="back" to={backTo}>
        ‹ Tillbaka
      </Link>

      {state.status === 'loading' && <Loading text="Hämtar problemet…" />}

      {state.status === 'error' && (
        <ErrorMessage message={state.message} onRetry={state.canRetry ? retry : undefined} />
      )}

      {state.status === 'ready' && <IssueContent issue={state.issue} />}

      {canComment && <CommentForm issueId={issueId} onSaved={reload} />}
    </main>
  )
}

// Innehållet när problemet är hämtat: rubrik, status, beskrivning, vem som loggade och historiken.
function IssueContent({ issue }: { issue: IssueDetails }) {
  return (
    <>
      {/* Rubriken: var problemet finns, och under det kategori och arbetsplats. */}
      <div className="workplace">
        <h2>{issue.location}</h2>
        <small>
          {issue.categoryName} · {issue.workplaceName}
        </small>
      </div>

      {/* Statusen som en märkning. Klassen "status-Open" osv. ger den rätt färg i index.css. */}
      <div className="pills">
        <span className={`pill status-${issue.status}`}>{statusLabels[issue.status]}</span>
        {issue.isRecurring && <span className="pill">↻ Återkommande</span>}
      </div>

      <p className="description">{issue.description}</p>

      <p className="empty">
        Loggad av {issue.createdByName}, {formatWhen(issue.createdAt)}
      </p>

      <div className="sec">Historik</div>

      {/* Historiken är en ordnad lista (<ol>), eftersom ordningen betyder något: äldst först. */}
      <ol className="history">
        {issue.history.map((item, index) => (
          // Historiken går bara att lägga till i och sorteras aldrig om, så radens plats duger som "key".
          <li key={index}>
            <time>{formatWhen(item.at)}</time>
            <span>{describeEvent(item)}</span>
          </li>
        ))}
      </ol>
    </>
  )
}

// En rad i historiken som text, som i wireframen: "Ida: loggade" eller "Ida: tekniker kallad".
// För en stängning står den nya statusen först, följd av vad som gjordes.
function describeEvent(item: IssueHistoryItem): string {
  if (item.type === 'Created') {
    return `${item.userName}: loggade`
  }

  if (item.type === 'Closed' && item.toStatus !== null) {
    return `${item.userName}: ${statusLabels[item.toStatus]} – ${item.comment ?? ''}`
  }

  return `${item.userName}: ${item.comment ?? ''}`
}

// Formuläret för att kommentera ett problem (US-1.5), t.ex. "tekniker kallad".
// "onSaved" är en funktion som vyn ovanför skickar in. Den anropas när kommentaren är sparad,
// och vyn hämtar då problemet igen så att kommentaren syns i historiken.
function CommentForm({ issueId, onSaved }: { issueId: number; onSaved: () => void }) {
  const { logout } = useAuth()

  // Det användaren har skrivit i fältet.
  const [text, setText] = useState('')

  // Sant medan anropet pågår. Då är fältet och knappen avstängda, så att samma kommentar inte skickas två gånger.
  const [isSaving, setIsSaving] = useState(false)

  // Felet från API:t, t.ex. "Kommentar måste anges.", eller null när det inte finns något fel.
  const [error, setError] = useState<string | null>(null)

  async function handleSubmit(event: FormEvent) {
    // Hindrar webbläsaren från att ladda om sidan, som den annars gör när ett formulär skickas.
    event.preventDefault()
    setIsSaving(true)
    setError(null)

    try {
      // Texten skickas som den är. Det är API:t som avgör om den duger, även om den är tom (beslut 39).
      await addComment(issueId, text)

      // Sparat: fältet töms och vyn hämtar problemet igen.
      setText('')
      onSaved()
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
    <form className="form comment-form" onSubmit={handleSubmit} noValidate>
      <label>
        Kommentar
        <textarea
          value={text}
          onChange={(event) => setText(event.target.value)}
          placeholder="Vad har gjorts hittills?"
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
        {isSaving ? 'Sparar…' : 'Spara kommentar'}
      </button>
    </form>
  )
}