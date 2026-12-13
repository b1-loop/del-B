import { useEffect, useState } from 'react'
import type { FormEvent } from 'react'
import { Link, Navigate, useNavigate, useParams } from 'react-router'
import { getCategories } from '../api/categories.ts'
import type { Category } from '../api/categories.ts'
import { ApiError } from '../api/client.ts'
import { correctIssue, getIssue, severityLabels } from '../api/issues.ts'
import type { IssueDetails, IssueSeverity } from '../api/issues.ts'
import { useAuth } from '../auth/AuthContext.ts'
import { ErrorMessage } from '../components/ErrorMessage.tsx'
import { FieldError } from '../components/FieldError.tsx'
import { Loading } from '../components/Loading.tsx'

// Längsta tillåtna texter. Samma värden som i backendens Issue och i formuläret "Logga problem".
const MAX_LOCATION_LENGTH = 100
const MAX_DESCRIPTION_LENGTH = 1000

// Sidan på adressen /problem/:id/ratta (US-1.8, UC-9). Formuläret är ifyllt med det som står på problemet,
// och användaren ändrar det som var fel. Vem som helst kan skriva adressen, men det gör inget:
// API:t avgör vem som får rätta, både när problemet hämtas (canCorrect) och när rättningen skickas (MB-7).
export function CorrectIssuePage() {
  const { id } = useParams()
  const issueId = Number(id)

  // En adress som inte innehåller ett positivt heltal kan inte vara ett problem.
  if (!Number.isInteger(issueId) || issueId <= 0) {
    return <Navigate to="/" replace />
  }

  return <CorrectIssueLoader key={issueId} issueId={issueId} />
}

// Det som formuläret behöver innan det kan visas: problemet och kategorierna till listan.
type LoadState =
  | { status: 'loading' }
  | { status: 'error'; message: string; canRetry: boolean }
  | { status: 'ready'; issue: IssueDetails; categories: Category[] }

// Hämtar problemet och kategorierna, och visar sedan formuläret.
function CorrectIssueLoader({ issueId }: { issueId: number }) {
  const { logout } = useAuth()
  const [load, setLoad] = useState<LoadState>({ status: 'loading' })
  const [attempt, setAttempt] = useState(0)

  // Samma mönster som i de andra vyerna: hämta när sidan visas, och igen när "attempt" ändras.
  useEffect(() => {
    let cancelled = false

    Promise.all([getIssue(issueId), getCategories()])
      .then(([issue, categories]) => {
        if (!cancelled) setLoad({ status: 'ready', issue, categories })
      })
      .catch((caught: unknown) => {
        if (cancelled) return

        if (caught instanceof ApiError && caught.status === 401) {
          logout()
          return
        }

        const message = caught instanceof ApiError ? caught.message : 'Något gick fel. Försök igen om en stund.'
        const canRetry = !(caught instanceof ApiError && caught.status === 403)
        setLoad({ status: 'error', message, canRetry })
      })

    return () => {
      cancelled = true
    }
  }, [issueId, attempt, logout])

  function retry() {
    setLoad({ status: 'loading' })
    setAttempt((current) => current + 1)
  }

  // Hämtar problemet igen utan att byta till "Hämtar…". Används när API:t har svarat 409,
  // så att nästa försök skickar med den senaste versionen.
  function reload() {
    setAttempt((current) => current + 1)
  }

  return (
    <main className="screen">
      <Link className="back" to={`/problem/${issueId}`}>
        ‹ Tillbaka
      </Link>

      {load.status === 'loading' && <Loading text="Hämtar problemet…" />}

      {load.status === 'error' && <ErrorMessage message={load.message} onRetry={load.canRetry ? retry : undefined} />}

      {/* API:t har svarat att problemet inte får rättas av den här användaren just nu.
          Då visas en förklaring i stället för ett formulär som ändå skulle ge nej. */}
      {load.status === 'ready' && !load.issue.canCorrect && (
        <p className="notice" role="note">
          {load.issue.status === 'Open'
            ? 'Du kan inte rätta det här problemet. Den som loggade det kan rätta det så länge skiftet pågår. Därefter kan skiftledaren göra det.'
            : 'Problemet är stängt och kan inte rättas. Det ligger kvar i arkivet.'}
        </p>
      )}

      {load.status === 'ready' && load.issue.canCorrect && (
        <CorrectIssueForm issue={load.issue} categories={load.categories} onConflict={reload} />
      )}
    </main>
  )
}

// Själva formuläret. "onConflict" anropas när någon annan har ändrat problemet under tiden.
function CorrectIssueForm({
  issue,
  categories,
  onConflict,
}: {
  issue: IssueDetails
  categories: Category[]
  onConflict: () => void
}) {
  const { logout } = useAuth()
  const navigate = useNavigate()

  // Fälten börjar med det som står på problemet. Värdet inom parentes används bara första gången,
  // så det användaren skriver ligger kvar även om problemet hämtas om efter ett 409.
  const [categoryId, setCategoryId] = useState(String(issue.categoryId))
  const [location, setLocation] = useState(issue.location)
  const [severity, setSeverity] = useState<IssueSeverity | ''>(issue.severity)
  const [description, setDescription] = useState(issue.description)

  const [isSaving, setIsSaving] = useState(false)
  const [fieldErrors, setFieldErrors] = useState<Record<string, string[]>>({})
  const [formError, setFormError] = useState<string | null>(null)

  async function handleSubmit(event: FormEvent) {
    // Hindrar webbläsaren från att ladda om sidan, som den annars gör när ett formulär skickas.
    event.preventDefault()
    setFieldErrors({})
    setFormError(null)
    setIsSaving(true)

    try {
      // Formuläret skickar det som står, och API:t svarar med vad som saknas. Reglerna finns då på ett ställe.
      // Versionen är den som hämtades senast, så att API:t kan se om någon annan har hunnit ändra problemet.
      await correctIssue(issue.id, {
        categoryId: categoryId === '' ? null : Number(categoryId),
        location,
        description,
        severity: severity === '' ? null : severity,
        version: issue.version,
      })

      // Sparat. Användaren kommer tillbaka till problemet, där rättningen nu syns i historiken.
      navigate(`/problem/${issue.id}`, { replace: true })
    } catch (caught) {
      if (caught instanceof ApiError && caught.status === 401) {
        logout()
        return
      }

      if (caught instanceof ApiError && caught.fieldErrors) {
        // 400 med fel per fält: de visas vid respektive fält (US-1.8, fjärde kriteriet).
        setFieldErrors(caught.fieldErrors)
      } else {
        // 409 betyder att någon annan har ändrat problemet (UC-9, flöde 4c). Problemet hämtas om,
        // så att nästa försök har rätt version. Det användaren har skrivit ligger kvar.
        if (caught instanceof ApiError && caught.status === 409) {
          onConflict()
        }

        // Alla andra fel, t.ex. 403 för att skiftet har hunnit ta slut, visas ovanför knappen.
        setFormError(caught instanceof ApiError ? caught.message : 'Något gick fel. Försök igen om en stund.')
      }

      setIsSaving(false)
    }
  }

  return (
    // noValidate stänger av webbläsarens egna felbubblor. Vi visar API:ts fel själva, på svenska.
    <form className="form" onSubmit={(event) => void handleSubmit(event)} noValidate>
      <div className="workplace">
        <h2>Rätta problem</h2>
        <small>{issue.workplaceName}</small>
      </div>

      {/* Talar om att en rättning inte tar bort något (MB-7). */}
      <p className="notice" role="note">
        Ändra det som blev fel. Det som stod förut sparas i historiken.
      </p>

      <label>
        Kategori
        <select
          value={categoryId}
          onChange={(event) => setCategoryId(event.target.value)}
          disabled={isSaving}
          aria-invalid={fieldErrors.categoryId !== undefined}
        >
          <option value="">Välj kategori</option>
          {categories.map((category) => (
            <option key={category.id} value={category.id}>
              {category.name}
            </option>
          ))}
        </select>
        <FieldError messages={fieldErrors.categoryId} />
      </label>

      <label>
        Plats
        <input
          value={location}
          onChange={(event) => setLocation(event.target.value)}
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
          onChange={(event) => setSeverity(event.target.value as IssueSeverity | '')}
          disabled={isSaving}
          aria-invalid={fieldErrors.severity !== undefined}
        >
          <option value="">Välj svårighetsgrad</option>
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

      <button className="btn" type="submit" disabled={isSaving}>
        {isSaving ? 'Sparar…' : 'Spara rättningen'}
      </button>
    </form>
  )
}
