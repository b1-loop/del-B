import { useEffect, useState } from 'react'
import { ApiError } from '../api/client.ts'
import { getActiveMessages, removeMessage } from '../api/messages.ts'
import type { ActiveMessage } from '../api/messages.ts'
import { useAuth } from '../auth/AuthContext.ts'
import { ErrorMessage } from '../components/ErrorMessage.tsx'
import { Loading } from '../components/Loading.tsx'
import { messageTimes } from '../utils/message.ts'

type LoadState =
  | { status: 'loading' }
  | { status: 'error'; message: string }
  | { status: 'ready'; messages: ActiveMessage[] }

type Props = {
  // Avgången vars meddelanden visas.
  departureId: number
  // Ett tal som formuläret ovanför räknar upp varje gång ett meddelande har skickats.
  // När talet ändras hämtas listan om, så att det nya meddelandet dyker upp utan omladdning.
  refreshKey: number
}

// Listan under formuläret i vyn "Meddelande": det passagerarna ser just nu, med en knapp för att ta bort (US-4.3).
// Komponenten ritas bara för skiftledare. Det är API:t som avgör vem som får se listan och ta bort.
export function ActiveMessages({ departureId, refreshKey }: Props) {
  const { logout } = useAuth()

  const [load, setLoad] = useState<LoadState>({ status: 'loading' })
  const [attempt, setAttempt] = useState(0)

  // Id för meddelandet som användaren har tryckt "Ta bort" på och ska bekräfta. null betyder att ingen fråga visas.
  const [confirmId, setConfirmId] = useState<number | null>(null)

  // Sant medan borttagningen skickas. Knapparna är då låsta, så att ett dubbeltryck inte ger två anrop.
  const [isRemoving, setIsRemoving] = useState(false)

  // Felet om borttagningen misslyckades.
  const [removeError, setRemoveError] = useState<string | null>(null)

  // Hämtar listan när komponenten visas, när ett nytt meddelande har skickats och efter "Försök igen".
  useEffect(() => {
    let cancelled = false

    getActiveMessages(departureId)
      .then((messages) => {
        if (!cancelled) setLoad({ status: 'ready', messages })
      })
      .catch((caught: unknown) => {
        if (cancelled) return

        if (caught instanceof ApiError && caught.status === 401) {
          logout()
          return
        }

        const message = caught instanceof ApiError ? caught.message : 'Något gick fel. Försök igen om en stund.'
        setLoad({ status: 'error', message })
      })

    return () => {
      cancelled = true
    }
  }, [departureId, refreshKey, attempt, logout])

  function retry() {
    setLoad({ status: 'loading' })
    setAttempt((current) => current + 1)
  }

  // Tar bort meddelandet som användaren har bekräftat.
  async function remove(messageId: number) {
    setRemoveError(null)
    setIsRemoving(true)

    try {
      await removeMessage(messageId)

      // Borttaget. Raden plockas ur listan direkt, utan att hela listan hämtas om.
      setLoad((current) =>
        current.status === 'ready'
          ? { status: 'ready', messages: current.messages.filter((message) => message.id !== messageId) }
          : current,
      )
      setConfirmId(null)
    } catch (caught) {
      if (caught instanceof ApiError && caught.status === 401) {
        logout()
        return
      }

      // Frågan ligger kvar, så att användaren kan försöka igen eller avbryta.
      setRemoveError(caught instanceof ApiError ? caught.message : 'Något gick fel. Försök igen om en stund.')
    } finally {
      setIsRemoving(false)
    }
  }

  return (
    <section className="form">
      <div className="sec">Visas för passagerarna just nu{load.status === 'ready' && ` (${load.messages.length})`}</div>

      {load.status === 'loading' && <Loading text="Hämtar meddelanden…" />}

      {load.status === 'error' && <ErrorMessage message={load.message} onRetry={retry} />}

      {load.status === 'ready' && load.messages.length === 0 && <p className="empty">Inga meddelanden visas just nu.</p>}

      {load.status === 'ready' && load.messages.length > 0 && (
        <ul className="issue-list">
          {load.messages.map((message) => (
            <li className="card message" key={message.id}>
              <p>{message.text}</p>
              <small>{messageTimes(message)}</small>

              {confirmId === message.id ? (
                // Frågan innan borttagningen. Ett borttaget meddelande går inte att få tillbaka i appen,
                // så ett enda tryck ska inte räcka. role="alert" gör att en skärmläsare läser upp frågan.
                <div className="message-actions" role="alert">
                  <b>Ta bort meddelandet?</b>
                  <button className="btn small" type="button" onClick={() => void remove(message.id)} disabled={isRemoving}>
                    {isRemoving ? 'Tar bort…' : 'Ja, ta bort'}
                  </button>
                  <button
                    className="btn ghost small"
                    type="button"
                    onClick={() => {
                      setConfirmId(null)
                      setRemoveError(null)
                    }}
                    disabled={isRemoving}
                  >
                    Avbryt
                  </button>
                </div>
              ) : (
                <div className="message-actions">
                  <button
                    className="btn ghost small"
                    type="button"
                    onClick={() => {
                      setConfirmId(message.id)
                      setRemoveError(null)
                    }}
                    disabled={isRemoving}
                  >
                    Ta bort
                  </button>
                </div>
              )}

              {confirmId === message.id && removeError && (
                <div className="error" role="alert">
                  {removeError}
                </div>
              )}
            </li>
          ))}
        </ul>
      )}
    </section>
  )
}
