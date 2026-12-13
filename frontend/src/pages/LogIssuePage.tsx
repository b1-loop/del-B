import { useEffect, useState } from 'react'
import type { FormEvent } from 'react'
import { Link, Navigate, useNavigate } from 'react-router'
import { getCategories } from '../api/categories.ts'
import type { Category } from '../api/categories.ts'
import { ApiError } from '../api/client.ts'
import { getDuplicate, logIssue, severityLabels } from '../api/issues.ts'
import type { IssueSeverity } from '../api/issues.ts'
import { getWorkplace } from '../api/workplaces.ts'
import type { OpenIssue, WorkplaceOverview } from '../api/workplaces.ts'
import { useAuth } from '../auth/AuthContext.ts'
import { ErrorMessage } from '../components/ErrorMessage.tsx'
import { Loading } from '../components/Loading.tsx'
import { formatWhen } from '../utils/time.ts'
import { describeWorkplace } from '../utils/workplace.ts'

// Längsta tillåtna texter. Samma värden som i backendens Issue. Fälten släpper inte in fler tecken än så,
// men det är bara en hjälp för användaren. Det är API:t som kontrollerar längden.
const MAX_LOCATION_LENGTH = 100
const MAX_DESCRIPTION_LENGTH = 1000

// Sidan på adressen /logga (US-1.1, wireframe V3). Problemet loggas alltid på användarens egen arbetsplats.
// Den som saknar arbetsplats (ruttansvarig och admin) får inte logga och skickas till startsidan.
// Det är för att inte visa ett formulär som ändå inte går att spara. Själva spärren sitter i API:t, som svarar 403.
export function LogIssuePage() {
  const { state } = useAuth()

  if (state.status !== 'loggedIn' || state.user.workplaceId === null) {
    return <Navigate to="/" replace />
  }

  return <LogIssueForm workplaceId={state.user.workplaceId} />
}

// Det som formuläret behöver innan det kan visas: arbetsplatsen till rubriken och kategorierna till listan.
type LoadState =
  | { status: 'loading' }
  | { status: 'error'; message: string }
  | { status: 'ready'; workplace: WorkplaceOverview; categories: Category[] }

// Själva formuläret. Det ligger i en egen komponent eftersom hooks inte får anropas efter en tidig "return".
function LogIssueForm({ workplaceId }: { workplaceId: number }) {
  const { logout } = useAuth()

  // useNavigate ger en funktion som byter adress från kod, här efter att problemet har sparats.
  const navigate = useNavigate()

  const [load, setLoad] = useState<LoadState>({ status: 'loading' })
  const [attempt, setAttempt] = useState(0)

  // Det användaren har fyllt i. Kategorin är text eftersom en <select> alltid har text som värde.
  // Tom text betyder att ingen kategori är vald.
  const [categoryId, setCategoryId] = useState('')
  const [location, setLocation] = useState('')
  const [description, setDescription] = useState('')

  // Svårighetsgraden. Tom text betyder att ingen nivå är vald. Den börjar tom med flit:
  // inget är förvalt, så att användaren måste ta ställning (S3).
  const [severity, setSeverity] = useState<IssueSeverity | ''>('')

  // Sant medan problemet sparas. Knappen är då låst, så att ett dubbeltryck inte ger två problem.
  const [isSaving, setIsSaving] = useState(false)

  // Felen per fält från API:t, t.ex. { location: ["Plats måste anges."] }.
  const [fieldErrors, setFieldErrors] = useState<Record<string, string[]>>({})

  // Ett fel som inte hör till ett visst fält, t.ex. att servern inte gick att nå.
  const [formError, setFormError] = useState<string | null>(null)

  // Problemet som redan är öppet på samma plats, när API:t har svarat med en dubblettvarning (US-1.3).
  // null betyder att ingen varning visas.
  const [duplicate, setDuplicate] = useState<OpenIssue | null>(null)

  // Hämtar arbetsplatsen och kategorierna när sidan visas. Samma mönster som i OpenIssues.
  useEffect(() => {
    let cancelled = false

    Promise.all([getWorkplace(workplaceId), getCategories()])
      .then(([workplace, categories]) => {
        if (!cancelled) setLoad({ status: 'ready', workplace, categories })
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
  }, [workplaceId, attempt, logout])

  function retry() {
    setLoad({ status: 'loading' })
    setAttempt((current) => current + 1)
  }

  // Körs när formuläret skickas, med knappen eller med Enter.
  function handleSubmit(event: FormEvent) {
    // Hindrar webbläsaren från att ladda om sidan, som den annars gör när ett formulär skickas.
    event.preventDefault()

    // Medan varningen visas betyder Enter ingenting. Användaren ska välja en av de två knapparna i varningen,
    // så att ingen sparar en dubblett av misstag.
    if (duplicate === null) {
      void save(false)
    }
  }

  // Skickar formuläret till API:t. "confirmDuplicate" är sant när användaren har valt "Spara ändå".
  async function save(confirmDuplicate: boolean) {
    setFieldErrors({})
    setFormError(null)
    setIsSaving(true)

    try {
      // Formuläret kontrollerar inte själv att fälten är ifyllda. Det skickar det som står där,
      // och API:t svarar med vad som saknas. Reglerna finns då på ett enda ställe.
      await logIssue(workplaceId, {
        categoryId: categoryId === '' ? null : Number(categoryId),
        location,
        description,
        // Tom text skickas som null. Då svarar API:t att svårighetsgraden måste väljas.
        severity: severity === '' ? null : severity,
        confirmDuplicate,
      })

      // Sparat. Användaren kommer till listan, där det nya problemet nu finns med.
      // "replace" tar bort formuläret ur historiken, så att bakåtknappen inte leder tillbaka till ett ifyllt formulär.
      navigate('/', { replace: true })
    } catch (caught) {
      if (caught instanceof ApiError && caught.status === 401) {
        logout()
        return
      }

      // 409 med ett befintligt problem: samma kategori och plats är redan öppet. Ingenting har sparats.
      // Varningen visas, och användaren väljer själv hur det ska gå vidare (US-1.3).
      const existing = getDuplicate(caught)

      if (existing) {
        setDuplicate(existing)
      } else if (caught instanceof ApiError && caught.fieldErrors) {
        // 400 med fel per fält: de visas vid respektive fält (US-1.1, andra kriteriet).
        setFieldErrors(caught.fieldErrors)
      } else {
        // Alla andra fel, t.ex. 403 eller att servern inte svarar, visas ovanför knappen.
        setFormError(caught instanceof ApiError ? caught.message : 'Något gick fel. Försök igen om en stund.')
      }

      // Det användaren har skrivit ligger kvar i fälten, så att inget behöver skrivas om.
      setIsSaving(false)
    }
  }

  return (
    <main className="screen">
      <Link className="back" to="/">
        ‹ Tillbaka
      </Link>

      {load.status === 'loading' && <Loading text="Hämtar formuläret…" />}

      {load.status === 'error' && <ErrorMessage message={load.message} onRetry={retry} />}

      {load.status === 'ready' && (
        // noValidate stänger av webbläsarens egna felbubblor. Vi visar API:ts fel själva, på svenska.
        <form className="form" onSubmit={handleSubmit} noValidate>
          <div className="workplace">
            <h2>Logga problem</h2>
            <small>
              {load.workplace.name} · {describeWorkplace(load.workplace)}
            </small>
          </div>

          <label>
            Kategori
            <select
              value={categoryId}
              onChange={(event) => {
                setCategoryId(event.target.value)
                // Varningen gällde den förra kategorin. Med en ny får API:t avgöra igen.
                setDuplicate(null)
              }}
              disabled={isSaving}
              aria-invalid={fieldErrors.categoryId !== undefined}
            >
              {/* Första raden har tomt värde och betyder "inget valt". */}
              <option value="">Välj kategori</option>
              {load.categories.map((category) => (
                <option key={category.id} value={category.id}>
                  {category.name}
                </option>
              ))}
            </select>
            <FieldError messages={fieldErrors.categoryId} />
          </label>

          {/* Hänvisningen till säkerhetsrapporteringen (US-1.2, KF-9). Den står direkt under kategorivalet
              och syns alltid, innan något är valt eller sparat, så att en säkerhetsfråga inte loggas här av misstag.
              role="note" talar om för en skärmläsare att det är en upplysning som hör till formuläret.
              Texten nämner inget särskilt system vid namn, eftersom caset är påhittat. */}
          <p className="notice" role="note">
            {/* Varningstecknet är bara dekoration. aria-hidden gör att en skärmläsare hoppar över det. */}
            <span aria-hidden="true">⚠ </span>
            <b>Säkerhetsfrågor loggas inte här.</b> Använd den vanliga säkerhetsrapporteringen. Är du osäker, fråga
            skiftledaren.
          </p>

          <label>
            Plats
            <input
              value={location}
              onChange={(event) => {
                setLocation(event.target.value)
                // Varningen gällde den förra platsen.
                setDuplicate(null)
              }}
              placeholder="t.ex. Hytt 7312"
              maxLength={MAX_LOCATION_LENGTH}
              disabled={isSaving}
              aria-invalid={fieldErrors.location !== undefined}
            />
            <FieldError messages={fieldErrors.location} />
          </label>

          <label>
            Svårighetsgrad
            <select
              value={severity}
              // En <select> lämnar alltid text. Värdena i listan är just de tre nivåerna och tom text,
              // och "as" talar om det för TypeScript, som inte kan se det själv.
              onChange={(event) => setSeverity(event.target.value as IssueSeverity | '')}
              disabled={isSaving}
              aria-invalid={fieldErrors.severity !== undefined}
            >
              {/* Första raden har tomt värde och betyder "inget valt". Den är vald från början (S3). */}
              <option value="">Välj svårighetsgrad</option>
              {/* Object.entries ger paren ur severityLabels: ["Low", "Låg"], ["Medium", "Medel"], ["High", "Hög"]. */}
              {Object.entries(severityLabels).map(([value, label]) => (
                <option key={value} value={value}>
                  {label}
                </option>
              ))}
            </select>
            <FieldError messages={fieldErrors.severity} />
          </label>

          <label>
            Beskrivning
            <textarea
              value={description}
              onChange={(event) => setDescription(event.target.value)}
              placeholder="Vad är fel? Vad har du gjort hittills?"
              rows={4}
              maxLength={MAX_DESCRIPTION_LENGTH}
              disabled={isSaving}
              aria-invalid={fieldErrors.description !== undefined}
            />
            <FieldError messages={fieldErrors.description} />
          </label>

          {formError && (
            <div className="error" role="alert">
              {formError}
            </div>
          )}

          {duplicate ? (
            // Dubblettvarningen (US-1.3) tar knappen "Spara":s plats, så att nästa steg är ett av de två valen.
            // role="alert" gör att en skärmläsare läser upp varningen när den dyker upp.
            <div className="notice duplicate" role="alert">
              <b>Det finns redan ett öppet problem på den här platsen.</b>
              <span>
                {duplicate.location} – {duplicate.categoryName} · loggat {formatWhen(duplicate.createdAt)} av{' '}
                {duplicate.createdByName}
              </span>

              {/* Första valet leder till det befintliga problemet, där det går att kommentera. Inget nytt sparas. */}
              <Link className="btn" to={`/problem/${duplicate.id}`}>
                Kommentera befintligt
              </Link>

              {/* Andra valet skickar samma formulär igen, nu med beskedet att användaren har sett varningen.
                  type="button" gör att knappen inte skickar formuläret på det vanliga sättet. */}
              <button className="btn ghost" type="button" onClick={() => void save(true)} disabled={isSaving}>
                {isSaving ? 'Sparar…' : 'Spara ändå'}
              </button>
            </div>
          ) : (
            <button className="btn" type="submit" disabled={isSaving}>
              {isSaving ? 'Sparar…' : 'Spara'}
            </button>
          )}
        </form>
      )}
    </main>
  )
}

// Felen för ett fält, direkt under fältet. Ritar ingenting om fältet inte har några fel.
// role="alert" gör att en skärmläsare läser upp felet när det dyker upp.
function FieldError({ messages }: { messages: string[] | undefined }) {
  if (!messages || messages.length === 0) {
    return null
  }

  return (
    <span className="field-error" role="alert">
      {messages.join(' ')}
    </span>
  )
}
