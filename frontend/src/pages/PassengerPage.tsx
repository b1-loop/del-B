import { useEffect, useState } from 'react'
import { useParams } from 'react-router'
import { ApiError } from '../api/client.ts'
import { getPublicMessages } from '../api/messages.ts'
import type { PublicDepartureMessages } from '../api/messages.ts'
import { ErrorMessage } from '../components/ErrorMessage.tsx'
import { Loading } from '../components/Loading.tsx'
import { formatTime, formatWhen } from '../utils/time.ts'

// Sidan på adressen /resa/{kod} (US-4.2, wireframe V8): passagerarna läser avgångens meddelanden.
// Den kräver ingen inloggning (KF-8) och ligger därför utanför RequireAuth i App.tsx.
// Sidan visar bara det som det publika anropet lämnar ut: rutten, avgångstiden och meddelandenas text och tid.
export function PassengerPage() {
  // useParams läser parametrarna ur adressen. /resa/abcd2345 ger code = "abcd2345".
  const { code } = useParams()

  return <PassengerMessages code={code ?? ''} />
}

// "notFound" är ett eget läge och inte ett vanligt fel: koden finns inte, och då hjälper det inte att försöka igen.
type LoadState =
  | { status: 'loading' }
  | { status: 'notFound' }
  | { status: 'error'; message: string }
  | { status: 'ready'; page: PublicDepartureMessages }

function PassengerMessages({ code }: { code: string }) {
  const [load, setLoad] = useState<LoadState>({ status: 'loading' })
  const [attempt, setAttempt] = useState(0)

  // Hämtar meddelandena när sidan visas. Sidan uppdaterar sig inte själv:
  // passageraren laddar om den för att se om något nytt har kommit (US-4.2, andra kriteriet).
  useEffect(() => {
    let cancelled = false

    getPublicMessages(code)
      .then((page) => {
        if (!cancelled) setLoad({ status: 'ready', page })
      })
      .catch((caught: unknown) => {
        if (cancelled) return

        // 404: koden finns inte. Sidan säger bara det, och ingenting annat (MB-4, UC-7 felflöde 1a).
        if (caught instanceof ApiError && caught.status === 404) {
          setLoad({ status: 'notFound' })
          return
        }

        // Här finns ingen utloggning vid 401, som på de andra sidorna. Sidan har ingen inloggning att förlora.
        const message = caught instanceof ApiError ? caught.message : 'Något gick fel. Försök igen om en stund.'
        setLoad({ status: 'error', message })
      })

    return () => {
      cancelled = true
    }
  }, [code, attempt])

  function retry() {
    setLoad({ status: 'loading' })
    setAttempt((current) => current + 1)
  }

  return (
    <main className="screen">
      {load.status === 'loading' && <Loading text="Hämtar meddelanden…" />}

      {load.status === 'error' && <ErrorMessage message={load.message} onRetry={retry} />}

      {load.status === 'notFound' && (
        <div className="workplace">
          <h2>Avgången hittades inte</h2>
          <small>Kontrollera att länken är rätt.</small>
        </div>
      )}

      {load.status === 'ready' && (
        <>
          <div className="workplace">
            <h2>Din resa</h2>
            <small>
              {load.page.routeName} · avgång {formatWhen(load.page.departsAt)}
            </small>
          </div>

          {load.page.messages.length === 0 ? (
            // US-4.2, tredje kriteriet.
            <p className="empty">Det finns inga nya meddelanden just nu.</p>
          ) : (
            <ul className="issue-list">
              {load.page.messages.map((message) => (
                // Meddelandena har inget id (det lämnas inte ut), så nyckeln sätts ihop av tiden och texten.
                <li className="card message" key={`${message.sentAt} ${message.text}`}>
                  <small>
                    {/* i-tecknet är bara dekoration. aria-hidden gör att en skärmläsare hoppar över det. */}
                    <span aria-hidden="true">ℹ </span>
                    {formatTime(message.sentAt)}
                  </small>
                  {/* Texten skrivs ut med {klamrar}. React gör då om tecken som < och > så att de visas som text.
                      Ett meddelande som innehåller <script> syns alltså som just de tecknen och körs aldrig (MB-5). */}
                  <p>{message.text}</p>
                </li>
              ))}
            </ul>
          )}
        </>
      )}
    </main>
  )
}
