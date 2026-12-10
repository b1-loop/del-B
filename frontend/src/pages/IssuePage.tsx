import { useEffect, useState } from 'react'
import { Link, Navigate, useParams } from 'react-router'
import { ApiError } from '../api/client.ts'
import { getIssue, statusLabels } from '../api/issues.ts'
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
// Sidan har inga knappar för att kommentera eller stänga än. De kommer med US-1.5 och US-1.6.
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
