import { useEffect, useState } from 'react'
import { ApiError } from '../api/client.ts'
import { getRouteMetrics } from '../api/routes.ts'
import type { RouteMetrics } from '../api/routes.ts'
import { useAuth } from '../auth/AuthContext.ts'
import { monthLabel, targetVerdict } from '../utils/metrics.ts'
import { ErrorMessage } from './ErrorMessage.tsx'
import { Loading } from './Loading.tsx'

// Samma tre lägen som i vyerna. Bara ett gäller åt gången.
type SectionState =
  | { status: 'loading' }
  | { status: 'error'; message: string; canRetry: boolean }
  | { status: 'ready'; metrics: RouteMetrics }

// Avsnittet "Mätvärden" på mönstersidan: de två mätvärdena från Del A:s tekniska plan, för en rutt.
// Det har en egen hämtning och egna lägen. Mätvärdena gäller hela rutten sedan start
// och ska inte hämtas om när filtren Period och Plats ändras på sidan runt omkring.
// Komponenten frågar inte vilken roll som tittar. Den som inte är ruttansvarig för rutten får 403 av API:t, och felet visas.
export function RouteMetricsSection({ routeId }: { routeId: number }) {
  const { logout } = useAuth()
  const [state, setState] = useState<SectionState>({ status: 'loading' })
  const [attempt, setAttempt] = useState(0)

  // Hämtar mätvärdena när avsnittet visas, och igen när "attempt" ändras.
  useEffect(() => {
    let cancelled = false

    getRouteMetrics(routeId)
      .then((metrics) => {
        if (!cancelled) setState({ status: 'ready', metrics })
      })
      .catch((caught: unknown) => {
        if (cancelled) return

        // 401 betyder att inloggningen har gått ut. Då ska användaren logga in igen.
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
  }, [routeId, attempt, logout])

  function retry() {
    setState({ status: 'loading' })
    setAttempt((current) => current + 1)
  }

  return (
    <>
      <div className="sec">Mätvärden (hela rutten, sedan start)</div>

      {state.status === 'loading' && <Loading text="Hämtar mätvärden…" />}

      {state.status === 'error' && <ErrorMessage message={state.message} onRetry={state.canRetry ? retry : undefined} />}

      {state.status === 'ready' && <MetricsContent metrics={state.metrics} />}
    </>
  )
}

// Innehållet när mätvärdena har hämtats.
function MetricsContent({ metrics }: { metrics: RouteMetrics }) {
  const { handovers } = metrics
  const verdict = targetVerdict(handovers.percent, handovers.targetPercent)

  return (
    <>
      <p className="empty">
        <b>Återkommande problem per månad.</b> Andelen av månadens loggade problem som var märkta som återkommande.
      </p>

      {metrics.recurringPerMonth.length === 0 ? (
        <p className="empty">Inga problem har loggats på rutten än.</p>
      ) : (
        <ul className="bars">
          {metrics.recurringPerMonth.map((month) => (
            <li key={`${month.year}-${month.month}`}>
              <span>{monthLabel(month.year, month.month)}</span>
              {/* Stapeln är bara en bild av talet bredvid. aria-hidden gör att en skärmläsare hoppar över den. */}
              <span className="meter" aria-hidden="true">
                <span style={{ width: `${month.percent}%` }} />
              </span>
              <b>
                {month.percent} % ({month.recurringIssues} av {month.totalIssues})
              </b>
            </li>
          ))}
        </ul>
      )}

      <p className="empty">
        <b>Överlämningar kvitterade inom 30 minuter.</b> Mål: minst {handovers.targetPercent} %.
      </p>

      {/* Tre olika lägen, och det första är inte ett dåligt resultat: finns inget att räkna på visas ingen procent. */}
      <div className="card closed">
        {verdict === 'none' ? (
          <b>Inga överlämningar att räkna på än.</b>
        ) : (
          <>
            <b>
              {handovers.percent} % ({handovers.inTime} av {handovers.counted})
            </b>
            <small>{verdict === 'reached' ? 'Målet nås.' : 'Målet nås inte.'}</small>
          </>
        )}
        {handovers.stillWithinTime > 0 && (
          <small>
            {handovers.stillWithinTime} väntar på kvittering och har inte haft sina 30 minuter än. De räknas inte.
          </small>
        )}
      </div>

      {/* Förklaringen av vad som räknas, så att talen går att lita på. */}
      <p className="empty">
        En överlämning som aldrig kvitteras räknas som för sen när 30 minuter har gått. Månaderna räknas i svensk tid,
        efter när problemen loggades.
      </p>
    </>
  )
}