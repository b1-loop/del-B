import { useEffect, useState } from 'react'
import type { FormEvent } from 'react'
import { Link } from 'react-router'
import { createUser, getAdminUsers, getAdminWorkplaces } from '../api/admin.ts'
import type { AdminUser, AdminWorkplace, CreatedUser } from '../api/admin.ts'
import { roleLabels } from '../api/auth.ts'
import { ApiError } from '../api/client.ts'
import { useAuth } from '../auth/AuthContext.ts'
import { ErrorMessage } from '../components/ErrorMessage.tsx'
import { Loading } from '../components/Loading.tsx'

type LoadState =
  | { status: 'loading' }
  | { status: 'error'; message: string }
  | { status: 'ready'; workplaces: AdminWorkplace[]; users: AdminUser[] }

// Adminvyn för användare (#85), på adressen /anvandare: ett formulär för att lägga in en användare,
// lösenordet som visas en gång, och en lista över de användare som finns.
// Sidan går att öppna för vem som helst som är inloggad, men det är API:t som avgör:
// alla andra än admin får 403, och då visas bara felet.
export function AdminUsersPage() {
  const { logout } = useAuth()

  const [load, setLoad] = useState<LoadState>({ status: 'loading' })

  // Räknas upp efter "Försök igen" och efter att en användare har lagts in. Då hämtas listorna om.
  const [attempt, setAttempt] = useState(0)

  // Det admin har fyllt i. Rollen och arbetsplatsen är text eftersom en <select> alltid har text som värde.
  const [employeeNumber, setEmployeeNumber] = useState('')
  const [name, setName] = useState('')
  const [role, setRole] = useState('')
  const [workplaceId, setWorkplaceId] = useState('')

  const [isSaving, setIsSaving] = useState(false)
  const [formError, setFormError] = useState<string | null>(null)

  // Användaren som senast lades in, med lösenordet. Det finns bara här, i sidans minne.
  // Det sparas inte i webbläsaren, och det försvinner när admin döljer det, lägger in nästa eller lämnar sidan.
  const [created, setCreated] = useState<CreatedUser | null>(null)

  useEffect(() => {
    let cancelled = false

    Promise.all([getAdminWorkplaces(), getAdminUsers()])
      .then(([workplaces, users]) => {
        if (!cancelled) setLoad({ status: 'ready', workplaces, users })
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

  // Körs när formuläret skickas. Som i de andra formulären kontrollerar sidan ingenting själv:
  // den skickar det som står där, och API:t svarar med vad som är fel.
  async function handleSubmit(event: FormEvent) {
    event.preventDefault()

    setFormError(null)
    // Det förra lösenordet tas bort från skärmen så fort nästa användare skickas in.
    setCreated(null)
    setIsSaving(true)

    try {
      const result = await createUser(employeeNumber, name, role === '' ? null : role, workplaceId === '' ? null : Number(workplaceId))

      // Inlagd. Numret och namnet töms, så att samma person inte läggs in en gång till av misstag.
      // Rollen och arbetsplatsen ligger kvar, eftersom flera nya ofta ska till samma ställe.
      setCreated(result)
      setEmployeeNumber('')
      setName('')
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

  return (
    <main className="screen">
      <Link className="back" to="/">
        ← Tillbaka
      </Link>

      {load.status === 'loading' && <Loading text="Hämtar användare…" />}

      {load.status === 'error' && <ErrorMessage message={load.message} onRetry={retry} />}

      {load.status === 'ready' && (
        <>
          {/* noValidate stänger av webbläsarens egna felbubblor. Vi visar API:ts fel själva, på svenska.
              autoComplete="off" gör att webbläsaren inte föreslår admins egna uppgifter i fälten. */}
          <form className="form" onSubmit={(event) => void handleSubmit(event)} noValidate autoComplete="off">
            <div className="workplace">
              <h2>Lägg in användare</h2>
              <small>Lösenordet slumpas och visas en gång.</small>
            </div>

            <label>
              Anställningsnummer
              {/* inputMode="numeric" ger sifferknappar på en telefon. Att numret bara får ha siffror avgör API:t. */}
              <input type="text" inputMode="numeric" value={employeeNumber} onChange={(event) => setEmployeeNumber(event.target.value)} disabled={isSaving} />
            </label>

            <label>
              Namn
              <input type="text" value={name} onChange={(event) => setName(event.target.value)} disabled={isSaving} />
            </label>

            <label>
              Roll
              {/* Bara de två roller som admin får lägga in. Skulle någon skicka en annan roll ändå svarar API:t 400. */}
              <select value={role} onChange={(event) => setRole(event.target.value)} disabled={isSaving}>
                <option value="">Välj roll</option>
                <option value="Staff">{roleLabels.Staff}</option>
                <option value="ShiftLeader">{roleLabels.ShiftLeader}</option>
              </select>
            </label>

            <label>
              Arbetsplats
              <select value={workplaceId} onChange={(event) => setWorkplaceId(event.target.value)} disabled={isSaving}>
                <option value="">Välj arbetsplats</option>
                {load.workplaces.map((workplace) => (
                  <option key={workplace.id} value={workplace.id}>
                    {workplace.name}
                  </option>
                ))}
              </select>
            </label>

            {formError && (
              <div className="error" role="alert">
                {formError}
              </div>
            )}

            {/* Kvittot med lösenordet. Uppgifterna kommer från API:t, så att det syns vad som faktiskt sparades. */}
            {created && (
              <div className="notice done password-receipt" role="status">
                <b>
                  {created.user.name} ({created.user.employeeNumber}) är inlagd.
                </b>
                <span>Lösenord:</span>
                <code className="password">{created.password}</code>
                <span>Skriv upp det nu och ge det till personen. Det visas inte igen och går inte att hämta.</span>
                <button className="btn small ghost" type="button" onClick={() => setCreated(null)}>
                  Klar, dölj lösenordet
                </button>
              </div>
            )}

            <button className="btn" type="submit" disabled={isSaving}>
              {isSaving ? 'Sparar…' : 'Lägg in användare'}
            </button>
          </form>

          <section className="form">
            <div className="sec">Användare ({load.users.length})</div>

            <ul className="issue-list">
              {load.users.map((user) => (
                <li className="card message" key={user.id}>
                  {/* Namnet skrivs ut som text. React gör om tecken som < och >, så ett namn kan aldrig bli kod på sidan. */}
                  <b>{user.name}</b>
                  <small>
                    {user.employeeNumber} · {roleLabels[user.role]}
                    {user.workplaceName !== null && ` · ${user.workplaceName}`}
                  </small>
                </li>
              ))}
            </ul>
          </section>
        </>
      )}
    </main>
  )
}
