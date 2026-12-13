import { useEffect, useState } from 'react'
import { Link, Navigate, useParams } from 'react-router'
import { ApiError } from '../api/client.ts'
import { getRoutePatterns } from '../api/routes.ts'
import type { RoutePatterns } from '../api/routes.ts'
import { useAuth } from '../auth/AuthContext.ts'
import { ErrorMessage } from '../components/ErrorMessage.tsx'
import { Loading } from '../components/Loading.tsx'
import { RouteMetricsSection } from '../components/RouteMetricsSection.tsx'
import { archiveSearchPath } from '../utils/archive.ts'
import { barPercent } from '../utils/patterns.ts'
import { patternPeriodOptions, periodStart } from '../utils/period.ts'
import type { Period } from '../utils/period.ts'

// Sidan på adressen /rutter/:id/monster (US-3.2, wireframe V6): antal problem per kategori
// och de mest återkommande platserna på en rutt. Ruttansvarig kommer hit från sin startsida.
// Sidan frågar inte vilken roll som tittar. Den som inte är ruttansvarig för rutten får 403 av API:t, och felet visas (MB-3).
export function PatternsPage() {
  const { id } = useParams()
  const routeId = Number(id)

  // En adress utan ett positivt heltal kan inte vara en rutt. Samma kontroll som i WorkplacePage.
  if (!Number.isInteger(routeId) || routeId <= 0) {
    return <Navigate to="/" replace />
  }

  // "key" gör att React bygger upp vyn på nytt om id i adressen byts.
  return <Patterns key={routeId} routeId={routeId} />
}

// Samma tre lägen som i de andra vyerna. Bara ett gäller åt gången.
type ViewState =
  | { status: 'loading' }
  | { status: 'error'; message: string; canRetry: boolean }
  | { status: 'ready'; patterns: RoutePatterns }

// Själva vyn. Den ligger i en egen komponent eftersom hooks inte får anropas efter en tidig "return".
function Patterns({ routeId }: { routeId: number }) {
  const { logout } = useAuth()

  // Vald period. "30 dagar" är förvalt, som i storyns första kriterium.
  const [period, setPeriod] = useState<Period>('month')

  // Vald arbetsplats i filtret "Plats". null betyder alla på rutten.
  const [workplaceId, setWorkplaceId] = useState<number | null>(null)

  const [state, setState] = useState<ViewState>({ status: 'loading' })
  const [attempt, setAttempt] = useState(0)

  // Arbetsplatserna till filtret, sparade från det senaste svaret. De behålls medan ett nytt svar hämtas,
  // så att filtret inte försvinner och kommer tillbaka varje gång perioden eller platsen byts.
  const [workplaces, setWorkplaces] = useState<RoutePatterns['workplaces']>([])
  const [routeName, setRouteName] = useState('')

  // Hämtar mönstren när sidan visas, och igen när perioden, platsen eller "attempt" ändras.
  useEffect(() => {
    let cancelled = false

    getRoutePatterns(routeId, periodStart(period), workplaceId)
      .then((patterns) => {
        if (cancelled) return

        setWorkplaces(patterns.workplaces)
        setRouteName(patterns.routeName)
        setState({ status: 'ready', patterns })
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
  }, [routeId, period, workplaceId, attempt, logout])

  function changePeriod(next: Period) {
    setState({ status: 'loading' })
    setPeriod(next)
  }

  // Listans värde är alltid text. En tom text betyder "Alla", och blir null.
  function changeWorkplace(value: string) {
    setState({ status: 'loading' })
    setWorkplaceId(value === '' ? null : Number(value))
  }

  function retry() {
    setState({ status: 'loading' })
    setAttempt((current) => current + 1)
  }

  // Nästa längre period, till förslaget i det tomma läget. "Senaste året" är den längsta, och då finns inget förslag.
  const currentIndex = patternPeriodOptions.findIndex((option) => option.value === period)
  const longerPeriod = patternPeriodOptions[currentIndex + 1]

  return (
    <main className="screen">
      <Link className="back" to="/">
        ‹ Tillbaka
      </Link>

      <div className="workplace">
        <h2>Mönster</h2>
        {/* Ruttens namn finns först när det första svaret har kommit. */}
        <small>{routeName === '' ? ' ' : routeName}</small>
      </div>

      <div className="form">
        <label>
          Period
          {/* "as Period" talar om för TypeScript att värdet är ett av valen i listan. */}
          <select value={period} onChange={(event) => changePeriod(event.target.value as Period)}>
            {patternPeriodOptions.map((option) => (
              <option key={option.value} value={option.value}>
                {option.label}
              </option>
            ))}
          </select>
        </label>

        <label>
          Plats
          <select value={workplaceId ?? ''} onChange={(event) => changeWorkplace(event.target.value)}>
            <option value="">Alla</option>
            {workplaces.map((workplace) => (
              <option key={workplace.id} value={workplace.id}>
                {workplace.name}
              </option>
            ))}
          </select>
        </label>
      </div>

      {state.status === 'loading' && <Loading text="Hämtar mönster…" />}

      {state.status === 'error' && <ErrorMessage message={state.message} onRetry={state.canRetry ? retry : undefined} />}

      {state.status === 'ready' && state.patterns.totalIssues === 0 && (
        // US-3.2, tredje kriteriet: ett tomt läge med förslag på en längre period.
        <div className="empty no-hits">
          <p>Inga problem loggades under perioden.</p>
          {longerPeriod ? (
            <button className="btn ghost" type="button" onClick={() => changePeriod(longerPeriod.value)}>
              Visa {longerPeriod.label.toLowerCase()}
            </button>
          ) : (
            <p>Det här är den längsta perioden som går att välja.</p>
          )}
        </div>
      )}

      {state.status === 'ready' && state.patterns.totalIssues > 0 && <PatternsContent patterns={state.patterns} />}

      {/* Förklaringen av vad som räknas, så att talen går att lita på. */}
      <p className="empty">
        Räknar problem som loggades under perioden, öppna som stängda. En plats är återkommande när samma kategori och
        plats har loggats minst två gånger på samma arbetsplats. Varje arbetsplats visar sina fem vanligaste.
      </p>

      {/* Mätvärdena visas först när mönstren har gått att hämta. Ruttens namn är tecknet på det.
          Den som får 403 på mönstren får då ett fel och inte två. Skyddet ligger ändå i API:t. */}
      {routeName !== '' && <RouteMetricsSection routeId={routeId} />}
    </main>
  )
}

// Innehållet när det finns problem: staplarna per kategori, och för varje arbetsplats de vanligaste återkommande problemen.
function PatternsContent({ patterns }: { patterns: RoutePatterns }) {
  // Den största kategorin står först, eftersom API:t har sorterat listan. Dess antal är hela stapelns bredd.
  const max = patterns.perCategory[0]?.count ?? 0

  return (
    <>
      <div className="sec">Per kategori ({patterns.totalIssues} problem)</div>

      <ul className="bars">
        {patterns.perCategory.map((category) => (
          <li key={category.categoryName}>
            <span>{category.categoryName}</span>
            {/* Stapeln är bara en bild av talet bredvid. aria-hidden gör att en skärmläsare hoppar över den
                och läser namnet och talet. */}
            <span className="meter" aria-hidden="true">
              <span style={{ width: `${barPercent(category.count, max)}%` }} />
            </span>
            <b>{category.count}</b>
          </li>
        ))}
      </ul>

      <div className="sec">Mest återkommande per arbetsplats</div>

      {/* En del per arbetsplats (S4): en lagning beställs för ett visst fartyg, så varje fartyg och terminalen
          har sin egen lista. API:t har redan delat upp och sorterat. Här ritas bara det som kom. */}
      {patterns.recurringPerWorkplace.map((workplace) => (
        // <section> med aria-labelledby talar om för en skärmläsare att delen hör ihop med sin rubrik.
        <section
          className="workplace-recurring"
          key={workplace.workplaceId}
          aria-labelledby={`recurring-${workplace.workplaceId}`}
        >
          <h3 id={`recurring-${workplace.workplaceId}`}>{workplace.workplaceName}</h3>

          {workplace.locations.length === 0 ? (
            // US-3.2, andra kriteriet: arbetsplatsen visas ändå, med beskedet att den inte har några.
            <p className="empty">Inga återkommande problem under perioden.</p>
          ) : (
            // En ordnad lista (<ol>), eftersom ordningen betyder något: flest först. Högst fem rader.
            <ol className="issue-list">
              {workplace.locations.map((location) => (
                <li key={`${location.categoryName}-${location.location}`}>
                  {/* Kortet länkar till arbetsplatsens arkiv med platsen som söktext, samma länk som på ett återkommande problem. */}
                  <Link className="card link" to={archiveSearchPath(workplace.workplaceId, location.location)}>
                    <b>
                      {location.location} – {location.categoryName}
                    </b>
                    <small>{location.count} gånger</small>
                  </Link>
                </li>
              ))}
            </ol>
          )}
        </section>
      ))}
    </>
  )
}
