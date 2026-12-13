import { useEffect, useState } from 'react'
import { Link } from 'react-router'
import { ApiError } from '../api/client.ts'
import { getManagedWorkplaces } from '../api/workplaces.ts'
import type { WorkplaceSummary, WorkplaceType } from '../api/workplaces.ts'
import { useAuth } from '../auth/AuthContext.ts'
import { ErrorMessage } from '../components/ErrorMessage.tsx'
import { Loading } from '../components/Loading.tsx'
import { distinctRoutes } from '../utils/patterns.ts'

// Samma tre lägen som i OpenIssues: laddar, fel eller klar. Listan finns bara i läget "ready".
type ViewState =
  | { status: 'loading' }
  | { status: 'error'; message: string }
  | { status: 'ready'; workplaces: WorkplaceSummary[] }

// Arbetsplatsens typ på svenska, för visning. API:t använder de engelska namnen.
const typeLabels: Record<WorkplaceType, string> = {
  Ship: 'Fartyg',
  Terminal: 'Terminal',
}

// Texterna i vyn, per sorts lista. Ruttansvarig ser arbetsplatserna på sina rutter, och admin ser alla (#87).
// Det är samma anrop och samma lista. API:t avgör vad som kommer tillbaka. Här skiljer sig bara orden.
const texts = {
  managed: {
    heading: 'Mina arbetsplatser',
    empty: 'Du är inte kopplad till någon rutt än.',
    note: 'Du ser alla arbetsplatser på dina rutter. Det är bara skiftledaren på plats som kan stänga ett problem.',
  },
  all: {
    heading: 'Alla arbetsplatser',
    empty: 'Det finns inga arbetsplatser än.',
    note: 'Du kan läsa problemen på alla arbetsplatser. Du kan inte logga, kommentera, rätta eller stänga problem.',
  },
}

// Listan över arbetsplatser att välja bland: för ruttansvarig de på hens rutter (US-5.2, andra kriteriet),
// för admin alla som finns (#87). Ingen av dem har en egen arbetsplats, utan väljer en här och ser sedan dess öppna problem.
// Vyn har inga knappar som ändrar något, eftersom båda bara får läsa.
// "scope" talar om vilka texter som ska visas. Det styr inte vad som hämtas.
export function ManagedWorkplaces({ scope }: { scope: 'managed' | 'all' }) {
  const { logout } = useAuth()
  const [state, setState] = useState<ViewState>({ status: 'loading' })

  // Ett tal som ökas när användaren trycker på "Försök igen". Det får useEffect nedan att köras om.
  const [attempt, setAttempt] = useState(0)

  // Hämtar listan när vyn visas, och igen när "attempt" ändras. Samma mönster som i OpenIssues.
  useEffect(() => {
    let cancelled = false

    getManagedWorkplaces()
      .then((workplaces) => {
        if (!cancelled) setState({ status: 'ready', workplaces })
      })
      .catch((caught: unknown) => {
        if (cancelled) return

        if (caught instanceof ApiError && caught.status === 401) {
          // Token har gått ut medan appen var öppen. Användaren loggas ut och kommer till inloggningen.
          logout()
          return
        }

        const message = caught instanceof ApiError ? caught.message : 'Något gick fel. Försök igen om en stund.'
        setState({ status: 'error', message })
      })

    return () => {
      cancelled = true
    }
  }, [attempt, logout])

  function retry() {
    setState({ status: 'loading' })
    setAttempt((current) => current + 1)
  }

  if (state.status === 'loading') {
    return <Loading text="Hämtar arbetsplatser…" />
  }

  if (state.status === 'error') {
    return <ErrorMessage message={state.message} onRetry={retry} />
  }

  const { workplaces } = state

  return (
    <>
      <div className="sec">
        {texts[scope].heading} ({workplaces.length})
      </div>

      {workplaces.length === 0 ? (
        <p className="empty">{texts[scope].empty}</p>
      ) : (
        <ul className="issue-list">
          {workplaces.map((workplace) => (
            <li key={workplace.id}>
              {/* Link byter vy utan att ladda om sidan. Adressen blir t.ex. /arbetsplatser/2. */}
              <Link className="card link" to={`/arbetsplatser/${workplace.id}`}>
                <b>{workplace.name}</b>
                <small>
                  {typeLabels[workplace.type]} · {workplace.routeName}
                </small>
                <small>{describeCount(workplace.openIssueCount)}</small>
              </Link>
            </li>
          ))}
        </ul>
      )}

      {/* En knapp per rutt till mönstervyn (US-3.2). En ruttansvarig kan ha flera rutter, och mönstren visas per rutt.
          Bara ruttansvarig och admin ser den här vyn, och API:t nekar alla andra som skriver adressen. */}
      {distinctRoutes(workplaces).map((route) => (
        <Link key={route.id} className="btn ghost" to={`/rutter/${route.id}/monster`}>
          Mönster: {route.name}
        </Link>
      ))}

      <p className="empty">{texts[scope].note}</p>
    </>
  )
}

// Antalet öppna problem som text, med rätt böjning: "Inga öppna problem", "1 öppet problem", "3 öppna problem".
function describeCount(count: number): string {
  if (count === 0) return 'Inga öppna problem'
  return count === 1 ? '1 öppet problem' : `${count} öppna problem`
}
