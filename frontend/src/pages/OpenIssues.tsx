import { useEffect, useState } from 'react'
import { Link } from 'react-router'
import { ApiError } from '../api/client.ts'
import { getOpenIssues, getWorkplace } from '../api/workplaces.ts'
import type { OpenIssue, WorkplaceOverview } from '../api/workplaces.ts'
import { useAuth } from '../auth/AuthContext.ts'
import { ErrorMessage } from '../components/ErrorMessage.tsx'
import { Loading } from '../components/Loading.tsx'
import { formatDate, formatTime, formatWhen } from '../utils/time.ts'

// De tre lägen som vyn kan vara i. Bara ett gäller åt gången, så vyn kan aldrig visa
// en gammal lista och ett felmeddelande samtidigt. Listan finns bara i läget "ready".
type ViewState =
  | { status: 'loading' }
  // "canRetry" säger om det är någon mening med att försöka igen. Det är det inte när API:t har nekat åtkomst.
  | { status: 'error'; message: string; canRetry: boolean }
  | { status: 'ready'; workplace: WorkplaceOverview; issues: OpenIssue[] }

// De öppna problemen på en arbetsplats (US-1.4, wireframe V2).
// För personal och skiftledare är det startvyn, med deras egen arbetsplats. Ruttansvarig öppnar samma vy
// för en arbetsplats på sin rutt (US-5.2). "workplaceId" skickas in av sidan som visar vyn.
// Vyn frågar inte vilken roll som tittar. Får användaren inte se arbetsplatsen svarar API:t 403, och felet visas.
export function OpenIssues({ workplaceId }: { workplaceId: number }) {
  const { logout } = useAuth()
  const [state, setState] = useState<ViewState>({ status: 'loading' })

  // Ett tal som ökas när användaren trycker på "Försök igen". Det får useEffect nedan att köras om.
  const [attempt, setAttempt] = useState(0)

  // Hämtar arbetsplatsen och problemen när vyn visas, och igen när "attempt" ändras.
  useEffect(() => {
    // Sätts till true om vyn försvinner innan svaret kommer. Då ska svaret inte användas.
    let cancelled = false

    // Promise.all skickar båda anropen samtidigt och väntar tills båda har svarat.
    // Det går fortare än att vänta på det ena innan det andra skickas. Går ett av dem fel hamnar vi i catch.
    Promise.all([getWorkplace(workplaceId), getOpenIssues(workplaceId)])
      .then(([workplace, issues]) => {
        if (!cancelled) setState({ status: 'ready', workplace, issues })
      })
      .catch((caught: unknown) => {
        if (cancelled) return

        if (caught instanceof ApiError && caught.status === 401) {
          // Token har gått ut medan appen var öppen. Användaren loggas ut och kommer till inloggningen.
          logout()
          return
        }

        // Alla andra fel visas med texten från API:t, t.ex. att servern inte går att nå.
        const message = caught instanceof ApiError ? caught.message : 'Något gick fel. Försök igen om en stund.'

        // 403 betyder att användaren inte får se arbetsplatsen. Svaret blir detsamma hur många gånger man frågar,
        // så då visas ingen "Försök igen". Vid andra fel (t.ex. att servern inte svarar) kan ett nytt försök hjälpa.
        const canRetry = !(caught instanceof ApiError && caught.status === 403)
        setState({ status: 'error', message, canRetry })
      })

    // Städfunktionen: React anropar den när vyn försvinner eller effekten körs om.
    return () => {
      cancelled = true
    }
  }, [workplaceId, attempt, logout])

  function retry() {
    setState({ status: 'loading' })
    setAttempt((current) => current + 1)
  }

  if (state.status === 'loading') {
    return <Loading text="Hämtar öppna problem…" />
  }

  if (state.status === 'error') {
    // ErrorMessage ritar bara knappen om den får en funktion. "undefined" betyder "ingen knapp".
    return <ErrorMessage message={state.message} onRetry={state.canRetry ? retry : undefined} />
  }

  // Härifrån vet TypeScript att läget är "ready", så workplace och issues finns.
  const { workplace, issues } = state

  return (
    <>
      {/* Rubriken: var jag är, och för ett fartyg vilken avgång som pågår. */}
      <div className="workplace">
        <h2>{workplace.name}</h2>
        <small>{describeWorkplace(workplace)}</small>
      </div>

      <div className="sec">Öppna problem ({issues.length})</div>

      {/* Tom lista är ett eget läge med en egen text, inte bara en tom yta. */}
      {issues.length === 0 ? (
        <p className="empty">Inga öppna problem här.</p>
      ) : (
        <ul className="issue-list">
          {/* map gör om varje problem till ett kort. "key" hjälper React att hålla isär korten när listan ändras. */}
          {issues.map((issue) => (
            <IssueCard key={issue.id} issue={issue} workplace={workplace} />
          ))}
        </ul>
      )}

      {/* Samma förklarande rad som i prototypen. Den säger varför gamla problem ligger kvar (KF-3, KF-4). */}
      <p className="empty">
        {workplace.type === 'Ship'
          ? 'Öppna problem följer med fartyget till nästa avgång tills skiftledaren stänger dem.'
          : 'Problem i terminalen hör till terminalen och inte till en avgång.'}
      </p>
    </>
  )
}

// Raden under arbetsplatsens namn. För ett fartyg: rutten och om det är ute eller i hamn.
// För en terminal: bara rutten, eftersom en terminal inte har några avgångar (US-1.7).
function describeWorkplace(workplace: WorkplaceOverview): string {
  if (workplace.type === 'Terminal') {
    return workplace.routeName
  }

  return workplace.ongoingDeparture
    ? `${workplace.routeName} · avgick ${formatTime(workplace.ongoingDeparture.departsAt)}`
    : `${workplace.routeName} · i hamn`
}

// Ett kort i listan: plats och kategori, när och av vem problemet loggades,
// och märkningar om det är återkommande eller följer med från en tidigare avgång.
function IssueCard({ issue, workplace }: { issue: OpenIssue; workplace: WorkplaceOverview }) {
  // Problemet "följer med" om det loggades innan den pågående avgången gick (US-1.4, andra kriteriet).
  // Tiderna är text i samma UTC-format, så de görs om till Date innan de jämförs.
  const departure = workplace.ongoingDeparture
  const isCarriedOver = departure !== null && new Date(issue.createdAt) < new Date(departure.departsAt)

  return (
    <li>
      {/* Hela kortet är en länk till problemets detaljsida. Link byter vy utan att ladda om sidan. */}
      <Link className="card" to={`/problem/${issue.id}`}>
        <b>
          {issue.location} – {issue.categoryName}
        </b>
        <small>
          Öppen · {formatWhen(issue.createdAt)} · {issue.createdByName}
        </small>

        {/* "villkor && element" ritar elementet bara när villkoret är sant. */}
        {issue.isRecurring && (
          <small>
            <span className="pill">↻ Återkommande</span>
          </small>
        )}
        {isCarriedOver && <small>Följer med från {formatDate(issue.createdAt)}</small>}
      </Link>
    </li>
  )
}
