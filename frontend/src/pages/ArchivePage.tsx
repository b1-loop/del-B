import { useEffect, useState } from 'react'
import type { FormEvent } from 'react'
import { Link, Navigate, useParams, useSearchParams } from 'react-router'
import { ApiError } from '../api/client.ts'
import { MAX_SEARCH_RESULTS, searchClosedIssues, statusLabels } from '../api/issues.ts'
import type { ClosedIssue } from '../api/issues.ts'
import { getWorkplace } from '../api/workplaces.ts'
import type { WorkplaceOverview } from '../api/workplaces.ts'
import { useAuth } from '../auth/AuthContext.ts'
import { ErrorMessage } from '../components/ErrorMessage.tsx'
import { Loading } from '../components/Loading.tsx'
import { periodOptions, periodStart } from '../utils/period.ts'
import type { Period } from '../utils/period.ts'
import { formatFullDate } from '../utils/time.ts'

// Längsta söktext. Samma värde som backendens IssueService.MaxSearchLength. Fältet släpper inte in fler tecken,
// men det är bara en hjälp för användaren. Det är API:t som kontrollerar längden.
const MAX_QUERY_LENGTH = 100

// Sidan på adressen /arbetsplatser/:id/arkiv (US-3.3, wireframe V9): sökning bland arbetsplatsens stängda problem.
// Personal och skiftledare kommer hit från startsidan, ruttansvarig från en arbetsplats på sin rutt.
// Sidan frågar inte vilken roll som tittar. Får användaren inte se arbetsplatsen svarar API:t 403, och felet visas (MB-3).
export function ArchivePage() {
  const { id } = useParams()
  const workplaceId = Number(id)

  // En adress utan ett positivt heltal kan inte vara en arbetsplats. Samma kontroll som i WorkplacePage.
  if (!Number.isInteger(workplaceId) || workplaceId <= 0) {
    return <Navigate to="/" replace />
  }

  // "key" gör att React bygger upp vyn på nytt om id i adressen byts.
  return <Archive key={workplaceId} workplaceId={workplaceId} />
}

// Lägena som träfflistan kan vara i. Bara ett gäller åt gången.
type ViewState =
  | { status: 'loading' }
  | { status: 'error'; message: string; canRetry: boolean }
  | { status: 'ready'; workplace: WorkplaceOverview; hits: ClosedIssue[] }

// Själva vyn. Den ligger i en egen komponent eftersom hooks inte får anropas efter en tidig "return".
function Archive({ workplaceId }: { workplaceId: number }) {
  const { state: auth, logout } = useAuth()

  // useSearchParams läser det som står efter frågetecknet i adressen. Länken från ett återkommande problem
  // skickar med platsen, t.ex. /arbetsplatser/1/arkiv?q=Hytt+7312 (US-3.1). Utan "q" börjar sökfältet tomt.
  // Texten kortas till fältets längsta längd, så att en för lång adress inte ger ett fel från API:t.
  const [searchParams] = useSearchParams()
  const initialQuery = (searchParams.get('q') ?? '').trim().slice(0, MAX_QUERY_LENGTH)

  // Det som står i sökfältet just nu, medan användaren skriver.
  // Värdet inom parentes används bara första gången vyn ritas. Därefter äger useState värdet.
  const [text, setText] = useState(initialQuery)

  // Det som det senast söktes på. Sökningen görs när användaren trycker på "Sök" eller Enter,
  // inte för varje bokstav, så att API:t inte får ett anrop per tangenttryck.
  const [query, setQuery] = useState(initialQuery)

  // Vald period. "Senaste året" är förvalt (KF-4).
  const [period, setPeriod] = useState<Period>('year')

  const [state, setState] = useState<ViewState>({ status: 'loading' })
  const [attempt, setAttempt] = useState(0)

  // Söker när sidan visas, och igen när söktexten, perioden eller "attempt" ändras.
  // Arbetsplatsen hämtas samtidigt, till rubriken. Samma mönster som i OpenIssues.
  useEffect(() => {
    let cancelled = false

    Promise.all([getWorkplace(workplaceId), searchClosedIssues(workplaceId, query, periodStart(period))])
      .then(([workplace, hits]) => {
        if (!cancelled) setState({ status: 'ready', workplace, hits })
      })
      .catch((caught: unknown) => {
        if (cancelled) return

        if (caught instanceof ApiError && caught.status === 401) {
          logout()
          return
        }

        const message = caught instanceof ApiError ? caught.message : 'Något gick fel. Försök igen om en stund.'

        // 403 blir detsamma hur många gånger man frågar. Då visas ingen "Försök igen".
        const canRetry = !(caught instanceof ApiError && caught.status === 403)
        setState({ status: 'error', message, canRetry })
      })

    return () => {
      cancelled = true
    }
  }, [workplaceId, query, period, attempt, logout])

  // Körs när sökformuläret skickas, med knappen eller med Enter.
  function handleSubmit(event: FormEvent) {
    event.preventDefault()

    // Samma söktext en gång till ger ingen ändring, och då körs effekten inte om. Därför räknas "attempt" upp också,
    // så att "Sök" alltid hämtar på nytt.
    setState({ status: 'loading' })
    setQuery(text.trim())
    setAttempt((current) => current + 1)
  }

  function changePeriod(next: Period) {
    setState({ status: 'loading' })
    setPeriod(next)
  }

  function retry() {
    setState({ status: 'loading' })
    setAttempt((current) => current + 1)
  }

  // Vart "Tillbaka" leder: personal och skiftledare har sin lista på startsidan,
  // ruttansvarig kom från arbetsplatsens sida.
  const hasOwnWorkplace = auth.status === 'loggedIn' && auth.user.workplaceId !== null
  const backTo = hasOwnWorkplace ? '/' : `/arbetsplatser/${workplaceId}`

  return (
    <main className="screen">
      <Link className="back" to={backTo}>
        ‹ Tillbaka
      </Link>

      <div className="workplace">
        <h2>Arkiv</h2>
        {/* Arbetsplatsens namn finns först när det första svaret har kommit. */}
        <small>{state.status === 'ready' ? state.workplace.name : ' '}</small>
      </div>

      {/* role="search" talar om för en skärmläsare att det här är sidans sökfunktion. */}
      <form className="form" role="search" onSubmit={handleSubmit}>
        <label>
          Sök
          <input
            type="search"
            value={text}
            onChange={(event) => setText(event.target.value)}
            placeholder="Sök på plats eller kategori"
            maxLength={MAX_QUERY_LENGTH}
          />
        </label>

        <label>
          Period
          {/* "as Period" talar om för TypeScript att värdet är ett av de tre valen. Det stämmer, eftersom listan
              bara innehåller dem. */}
          <select value={period} onChange={(event) => changePeriod(event.target.value as Period)}>
            {periodOptions.map((option) => (
              <option key={option.value} value={option.value}>
                {option.label}
              </option>
            ))}
          </select>
        </label>

        <button className="btn" type="submit">
          Sök
        </button>
      </form>

      {state.status === 'loading' && <Loading text="Söker i arkivet…" />}

      {state.status === 'error' && <ErrorMessage message={state.message} onRetry={state.canRetry ? retry : undefined} />}

      {state.status === 'ready' && (
        <>
          <div className="sec">
            {state.hits.length} {state.hits.length === 1 ? 'träff' : 'träffar'}
          </div>

          {state.hits.length === 0 ? (
            // US-3.3, tredje kriteriet: "Inga träffar" och ett förslag på en bredare sökning.
            // Förslaget beror på vad som går att bredda: perioden om den inte redan är "Allt", annars söktexten.
            <div className="empty no-hits">
              <p>Inga träffar.</p>
              {period !== 'all' ? (
                <button className="btn ghost" type="button" onClick={() => changePeriod('all')}>
                  Sök i hela arkivet
                </button>
              ) : query !== '' ? (
                <p>Prova färre eller kortare sökord, t.ex. bara hyttnumret.</p>
              ) : (
                <p>Inga problem har stängts på den här arbetsplatsen än.</p>
              )}
            </div>
          ) : (
            <ul className="issue-list">
              {state.hits.map((hit) => (
                <ClosedIssueCard key={hit.id} hit={hit} />
              ))}
            </ul>
          )}

          {/* API:t lämnar högst 50 träffar. Är listan full kan det finnas fler, och det ska användaren få veta. */}
          {state.hits.length === MAX_SEARCH_RESULTS && (
            <p className="empty">
              Visar de {MAX_SEARCH_RESULTS} senast stängda. Sök på en plats eller välj en kortare period för att se
              färre.
            </p>
          )}
        </>
      )}

      {/* Samma rad som i prototypen (KF-4). */}
      <p className="empty">Inget raderas. Stängda problem sparas och går att söka fram minst ett år bakåt.</p>
    </main>
  )
}

// Ett kort för en träff: plats och kategori, hur och när det stängdes, och vad som gjordes.
// Hela kortet är en länk till problemets sida, där hela historiken finns.
function ClosedIssueCard({ hit }: { hit: ClosedIssue }) {
  return (
    <li>
      {/* "closed" tar bort den röda kanten, som betyder status Öppen. */}
      <Link className="card closed" to={`/problem/${hit.id}`}>
        <b>
          {hit.location} – {hit.categoryName}
        </b>
        <small>
          <span className={`pill status-${hit.status}`}>{statusLabels[hit.status]}</span> {formatFullDate(hit.closedAt)} ·{' '}
          {hit.closedByName}
        </small>
        <span className="closing-comment">{hit.closingComment}</span>
      </Link>
    </li>
  )
}
