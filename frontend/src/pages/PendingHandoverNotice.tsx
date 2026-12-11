import { useEffect, useState } from 'react'
import { Link } from 'react-router'
import { ApiError } from '../api/client.ts'
import { getPendingHandovers } from '../api/handovers.ts'
import { useAuth } from '../auth/AuthContext.ts'
import { handoverNotice, type HandoverNotice } from '../utils/handoverNotice.ts'

// Hur ofta rutan frågar API:t igen, i millisekunder. En gång i minuten räcker: gränsen för påminnelsen är 30 minuter,
// så den dyker upp högst en minut för sent. Tätare än så ger bara fler anrop.
const refreshInterval = 60_000

// De tre lägen som rutan kan vara i. "failed" är ett eget läge och inte samma sak som "inget väntar":
// när anropet har misslyckats vet appen inte om något väntar, och då ska den inte se ut som om allt är lugnt.
type NoticeState =
  | { status: 'loading' }
  | { status: 'ready'; notice: HandoverNotice }
  | { status: 'failed' }

// En ruta överst på skiftledarens startsida som säger att en överlämning väntar på kvittering
// (UC-4 steg 1: "Skiftledaren loggar in och ser att det finns en ny överlämning").
// Rutan ritas bara om något väntar. Annars tar den ingen plats alls.
// Har en överlämning väntat i över 30 minuter byter rutan text och färg och blir en påminnelse (US-2.3).
// Rutan frågar om en gång i minuten, så att påminnelsen dyker upp även om appen står öppen och ingen laddar om sidan.
export function PendingHandoverNotice() {
  const { logout } = useAuth()
  const [state, setState] = useState<NoticeState>({ status: 'loading' })

  useEffect(() => {
    // Sätts till true om vyn försvinner innan svaret kommer. Då ska svaret inte användas.
    let cancelled = false

    // Frågar API:t vad som väntar. Körs direkt, och sedan en gång i minuten.
    const check = () => {
      getPendingHandovers()
        .then((pending) => {
          if (!cancelled) setState({ status: 'ready', notice: handoverNotice(pending) })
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
    }

    check()

    // setInterval kör funktionen om och om igen med ett fast mellanrum, tills den stoppas.
    const timer = setInterval(check, refreshInterval)

    // Städningen körs när vyn försvinner. Utan clearInterval hade frågorna fortsatt i bakgrunden
    // efter att användaren lämnat sidan eller loggat ut.
    return () => {
      cancelled = true
      clearInterval(timer)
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

  const { notice } = state

  if (notice.kind === 'none') {
    return null
  }

  if (notice.kind === 'reminder') {
    return (
      // Påminnelsen (US-2.3). role="alert" gör att en skärmläsare läser upp den direkt när den dyker upp,
      // eftersom den kan komma medan användaren gör något annat på sidan.
      <Link className="notice notice-link reminder" to="/overlamning" role="alert">
        {notice.text} Visa ›
      </Link>
    )
  }

  return (
    // Hela rutan är en länk till sidan Överlämning, där överlämningen kan läsas och kvitteras.
    <Link className="notice notice-link" to="/overlamning">
      {notice.text} Visa ›
    </Link>
  )
}
