import { useEffect, useState } from 'react'
import { Link } from 'react-router'
import { ApiError } from '../api/client.ts'
import { getPendingHandovers } from '../api/handovers.ts'
import { useAuth } from '../auth/AuthContext.ts'

// De tre lägen som rutan kan vara i. "failed" är ett eget läge och inte samma sak som "inget väntar":
// när anropet har misslyckats vet appen inte om något väntar, och då ska den inte se ut som om allt är lugnt.
type NoticeState =
  | { status: 'loading' }
  | { status: 'ready'; count: number }
  | { status: 'failed' }

// En ruta överst på skiftledarens startsida som säger att en överlämning väntar på kvittering
// (UC-4 steg 1: "Skiftledaren loggar in och ser att det finns en ny överlämning").
// Rutan ritas bara om något väntar. Annars tar den ingen plats alls.
export function PendingHandoverNotice() {
  const { logout } = useAuth()
  const [state, setState] = useState<NoticeState>({ status: 'loading' })

  useEffect(() => {
    // Sätts till true om vyn försvinner innan svaret kommer. Då ska svaret inte användas.
    let cancelled = false

    getPendingHandovers()
      .then((pending) => {
        if (!cancelled) setState({ status: 'ready', count: pending.length })
      })
      .catch((caught: unknown) => {
        if (cancelled) return

        if (caught instanceof ApiError && caught.status === 401) {
          // Token har gått ut medan appen var öppen. Användaren loggas ut och kommer till inloggningen.
          logout()
          return
        }

        setState({ status: 'failed' })
      })

    return () => {
      cancelled = true
    }
  }, [logout])

  // Medan svaret väntas ritas ingenting. En laddningstext här hade bara blinkat förbi ovanför listan.
  if (state.status === 'loading') {
    return null
  }

  if (state.status === 'failed') {
    // En dämpad rad och ingen röd felruta: rutan är en påminnelse, och ett fel i den ska inte skymma
    // listan över öppna problem. Men raden säger ärligt att appen inte vet, och ger en väg vidare.
    return (
      <p className="empty" role="status">
        Det gick inte att kontrollera om en överlämning väntar. <Link to="/overlamning">Öppna Överlämning ›</Link>
      </p>
    )
  }

  if (state.count === 0) {
    return null
  }

  return (
    // Hela rutan är en länk till sidan Överlämning, där överlämningen kan läsas och kvitteras.
    <Link className="notice notice-link" to="/overlamning">
      {state.count === 1 ? 'Du har en överlämning att kvittera.' : `Du har ${state.count} överlämningar att kvittera.`}{' '}
      Visa ›
    </Link>
  )
}
