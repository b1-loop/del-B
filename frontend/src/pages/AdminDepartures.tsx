import { useEffect, useState } from 'react'
import type { FormEvent } from 'react'
import { createDeparture, getAdminDepartures, getAdminShips } from '../api/admin.ts'
import type { AdminDeparture, AdminShip } from '../api/admin.ts'
import { ApiError } from '../api/client.ts'
import { useAuth } from '../auth/AuthContext.ts'
import { ErrorMessage } from '../components/ErrorMessage.tsx'
import { Loading } from '../components/Loading.tsx'
import { departureTimes, swedishTimeToUtc } from '../utils/adminDeparture.ts'

// Hur många avgångar listan visar som mest. Taket är högt satt med flit: admin ska kunna se avgången som just lades in,
// även när den ligger längst fram i tiden. Det finns bara som skydd mot en lista som växer utan slut.
const MAX_SHOWN = 100

type LoadState =
  | { status: 'loading' }
  | { status: 'error'; message: string }
  | { status: 'ready'; ships: AdminShip[]; departures: AdminDeparture[] }

// Adminvyn för avgångar (#49): ett formulär för att lägga in en avgång, och en lista över pågående och kommande.
// Den ritas på startsidan för den som har rollen Admin. Det är API:t som avgör vem som får: alla andra får 403.
export function AdminDepartures() {
  const { logout } = useAuth()

  const [load, setLoad] = useState<LoadState>({ status: 'loading' })

  // Räknas upp efter "Försök igen" och efter att en avgång har lagts in. Då hämtas fartyg och avgångar om.
  const [attempt, setAttempt] = useState(0)

  // Det admin har fyllt i. Fartyget är text eftersom en <select> alltid har text som värde.
  // Tiderna har formatet från fält av typen datetime-local, t.ex. "2026-12-12T08:00", och är svensk tid.
  const [shipId, setShipId] = useState('')
  const [departsAt, setDepartsAt] = useState('')
  const [arrivesAt, setArrivesAt] = useState('')

  const [isSaving, setIsSaving] = useState(false)
  const [formError, setFormError] = useState<string | null>(null)

  // Avgången som senast lades in, till kvittot. null betyder att ingen har lagts in än.
  const [created, setCreated] = useState<AdminDeparture | null>(null)

  useEffect(() => {
    let cancelled = false

    Promise.all([getAdminShips(), getAdminDepartures()])
      .then(([ships, departures]) => {
        if (!cancelled) setLoad({ status: 'ready', ships, departures })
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
  }, [attempt, logout])

  function retry() {
    setLoad({ status: 'loading' })
    setAttempt((current) => current + 1)
  }

  // Körs när formuläret skickas. Formuläret kontrollerar inte själv att fälten är ifyllda eller att tiderna går ihop:
  // det skickar det som står där, och API:t svarar med vad som är fel. Reglerna finns då på ett enda ställe.
  async function handleSubmit(event: FormEvent) {
    // Hindrar webbläsaren från att ladda om sidan, som den annars gör när ett formulär skickas.
    event.preventDefault()

    setFormError(null)
    setCreated(null)
    setIsSaving(true)

    try {
      // Klockslagen görs om från svensk tid till UTC innan de skickas. Ett tomt fält blir null.
      const departure = await createDeparture(shipId === '' ? null : Number(shipId), swedishTimeToUtc(departsAt), swedishTimeToUtc(arrivesAt))

      // Inlagd. Tiderna töms, så att samma avgång inte läggs in en gång till av misstag.
      // Fartyget ligger kvar, eftersom nästa avgång ofta gäller samma fartyg.
      setCreated(departure)
      setDepartsAt('')
      setArrivesAt('')
      setAttempt((current) => current + 1)
    } catch (caught) {
      if (caught instanceof ApiError && caught.status === 401) {
        logout()
        return
      }

      // Det admin har fyllt i ligger kvar, så att inget behöver skrivas om.
      setFormError(caught instanceof ApiError ? caught.message : 'Något gick fel. Försök igen om en stund.')
    } finally {
      setIsSaving(false)
    }
  }

  if (load.status === 'loading') {
    return <Loading text="Hämtar avgångar…" />
  }

  if (load.status === 'error') {
    return <ErrorMessage message={load.message} onRetry={retry} />
  }

  const shown = load.departures.slice(0, MAX_SHOWN)

  return (
    <>
      {/* noValidate stänger av webbläsarens egna felbubblor. Vi visar API:ts fel själva, på svenska. */}
      <form className="form" onSubmit={(event) => void handleSubmit(event)} noValidate>
        <div className="workplace">
          <h2>Lägg in avgång</h2>
          <small>Tiderna anges i svensk tid.</small>
        </div>

        <label>
          Fartyg
          <select value={shipId} onChange={(event) => setShipId(event.target.value)} disabled={isSaving}>
            {/* Första raden har tomt värde och betyder "inget valt". */}
            <option value="">Välj fartyg</option>
            {load.ships.map((ship) => (
              <option key={ship.id} value={ship.id}>
                {ship.name} · {ship.routeName}
              </option>
            ))}
          </select>
        </label>

        <label>
          Avgår
          {/* datetime-local är webbläsarens inbyggda fält för datum och klockslag. Det behövs inget paket för det. */}
          <input type="datetime-local" value={departsAt} onChange={(event) => setDepartsAt(event.target.value)} disabled={isSaving} />
        </label>

        <label>
          Ankommer
          <input type="datetime-local" value={arrivesAt} onChange={(event) => setArrivesAt(event.target.value)} disabled={isSaving} />
        </label>

        {formError && (
          <div className="error" role="alert">
            {formError}
          </div>
        )}

        {/* Kvittot. Tiderna kommer från API:t, så att det syns vad som faktiskt sparades. */}
        {created && (
          <p className="notice done" role="status">
            <b>Avgången är inlagd.</b> {created.shipName}, {departureTimes(created)}.
          </p>
        )}

        <button className="btn" type="submit" disabled={isSaving}>
          {isSaving ? 'Sparar…' : 'Lägg in avgång'}
        </button>
      </form>

      <section className="form">
        <div className="sec">Pågående och kommande avgångar ({load.departures.length})</div>

        {load.departures.length === 0 ? (
          <p className="empty">Inga avgångar är inlagda.</p>
        ) : (
          <ul className="issue-list">
            {shown.map((departure) => (
              <li className="card message" key={departure.id}>
                <b>{departure.shipName}</b>
                <small>
                  {departure.routeName} · {departureTimes(departure)}
                </small>
                {/* Länken till avgångens passagerarsida. Den öppnas i en ny flik. */}
                <a className="text-link" href={`/resa/${departure.publicCode}`} target="_blank" rel="noreferrer">
                  Passagerarsida
                </a>
              </li>
            ))}
          </ul>
        )}

        {load.departures.length > MAX_SHOWN && (
          <p className="empty">
            Visar de {MAX_SHOWN} närmaste av {load.departures.length}.
          </p>
        )}
      </section>
    </>
  )
}