import { useEffect, useState } from 'react'
import type { FormEvent } from 'react'
import { Link, Navigate, useParams } from 'react-router'
import { ApiError } from '../api/client.ts'
import { addComment, closeIssue, getIssue, statusLabels } from '../api/issues.ts'
import type { ClosingStatus, IssueDetails, IssueHistoryItem } from '../api/issues.ts'
import { useAuth } from '../auth/AuthContext.ts'
import { ErrorMessage } from '../components/ErrorMessage.tsx'
import { Loading } from '../components/Loading.tsx'
import { SeverityPill } from '../components/SeverityPill.tsx'
import { archiveSearchPath } from '../utils/archive.ts'
import { describePrevious } from '../utils/history.ts'
import { formatWhen } from '../utils/time.ts'

// Samma tre lägen som i de andra vyerna: laddar, fel eller klar. Problemet finns bara i läget "ready".
type ViewState =
  | { status: 'loading' }
  // "canRetry" är falskt när API:t har nekat åtkomst, eftersom svaret då blir detsamma varje gång.
  | { status: 'error'; message: string; canRetry: boolean }
  | { status: 'ready'; issue: IssueDetails }

// Sidan på adressen /problem/:id. Den visar ett problem med beskrivning och historik (wireframe V4).
// Vem som helst som är inloggad kan skriva vilken siffra som helst i adressen. Det är inget problem:
// API:t svarar 403 för ett problem användaren inte får se, och då visas bara felmeddelandet (MB-3).
// Under historiken finns ett fält för att kommentera (US-1.5) och, för skiftledaren, knapparna för att stänga (US-1.6).
export function IssuePage() {
  // useParams läser parametrarna i adressen. Värdet är alltid text, eller saknas.
  const { id } = useParams()
  const issueId = Number(id)

  // En adress som inte innehåller ett positivt heltal kan inte vara ett problem. Då skickas användaren till startsidan.
  if (!Number.isInteger(issueId) || issueId <= 0) {
    return <Navigate to="/" replace />
  }

  // "key" gör att React bygger upp vyn på nytt om id i adressen byts,
  // så att förra problemet inte blinkar förbi medan det nya hämtas.
  return <IssueView key={issueId} issueId={issueId} />
}

// Själva vyn. Den ligger i en egen komponent eftersom hooks (useState, useEffect) inte får anropas
// efter en tidig "return", och IssuePage ovanför lämnar tidigt när adressen är ogiltig.
function IssueView({ issueId }: { issueId: number }) {
  const { state: auth, logout } = useAuth()
  const [state, setState] = useState<ViewState>({ status: 'loading' })

  // Ett tal som ökas när användaren trycker på "Försök igen". Det får useEffect nedan att köras om.
  const [attempt, setAttempt] = useState(0)

  // Hämtar problemet när vyn visas, och igen när "attempt" ändras. Samma mönster som i OpenIssues.
  useEffect(() => {
    let cancelled = false

    getIssue(issueId)
      .then((issue) => {
        if (!cancelled) setState({ status: 'ready', issue })
      })
      .catch((caught: unknown) => {
        if (cancelled) return

        if (caught instanceof ApiError && caught.status === 401) {
          // Token har gått ut medan appen var öppen. Användaren loggas ut och kommer till inloggningen.
          logout()
          return
        }

        const message = caught instanceof ApiError ? caught.message : 'Något gick fel. Försök igen om en stund.'
        const canRetry = !(caught instanceof ApiError && caught.status === 403)
        setState({ status: 'error', message, canRetry })
      })

    return () => {
      cancelled = true
    }
  }, [issueId, attempt, logout])

  function retry() {
    setState({ status: 'loading' })
    setAttempt((current) => current + 1)
  }

  // Hämtar problemet igen efter att det har kommenterats eller stängts, så att den nya raden syns i historiken.
  // Används också när API:t svarar att någon annan har ändrat problemet (409): då visas det senaste läget.
  // Till skillnad från retry() byts vyn inte till "Hämtar…": det gamla innehållet står kvar tills det nya har kommit.
  function reload() {
    setAttempt((current) => current + 1)
  }

  // Ska kommentarsfältet visas? Bara för personal och skiftledare, på deras egen arbetsplats, och bara
  // för ett öppet problem. Det här är samma regel som API:t har, men här är den bara till för att inte visa
  // ett fält som ändå skulle ge nej. Den som går runt appen möter fortfarande API:ts kontroll (MB-3).
  const canComment =
    auth.status === 'loggedIn' &&
    state.status === 'ready' &&
    (auth.user.role === 'Staff' || auth.user.role === 'ShiftLeader') &&
    auth.user.workplaceId === state.issue.workplaceId &&
    state.issue.status === 'Open'

  // Ska knapparna för att stänga visas? Bara för skiftledaren (KF-1). Personalen ser dem aldrig (MB-1, andra punkten).
  // Även här är det API:t som avgör: personal som skickar anropet ändå får 403.
  const canClose = canComment && auth.user.role === 'ShiftLeader'

  // Vart "Tillbaka" leder. Personal och skiftledare har listan på startsidan.
  // Ruttansvarig kom från en arbetsplats lista och ska tillbaka dit. Vilken arbetsplats det var
  // vet vi först när problemet har hämtats. Innan dess, och vid fel, leder länken till startsidan.
  const hasOwnWorkplace = auth.status === 'loggedIn' && auth.user.workplaceId !== null
  const backTo = state.status === 'ready' && !hasOwnWorkplace ? `/arbetsplatser/${state.issue.workplaceId}` : '/'

  return (
    <main className="screen">
      <Link className="back" to={backTo}>
        ‹ Tillbaka
      </Link>

      {state.status === 'loading' && <Loading text="Hämtar problemet…" />}

      {state.status === 'error' && (
        <ErrorMessage message={state.message} onRetry={state.canRetry ? retry : undefined} />
      )}

      {state.status === 'ready' && <IssueContent issue={state.issue} />}

      {canComment && <IssueActions issue={state.issue} canClose={canClose} onChanged={reload} />}

      {/* Ett stängt problem går inte att ändra, men det finns kvar (KF-4). Texten är den från prototypen. */}
      {state.status === 'ready' && state.issue.status !== 'Open' && (
        <p className="empty">Stängt och arkiverat. Inget raderas.</p>
      )}
    </main>
  )
}

// Innehållet när problemet är hämtat: rubrik, status, beskrivning, vem som loggade och historiken.
function IssueContent({ issue }: { issue: IssueDetails }) {
  return (
    <>
      {/* Rubriken: var problemet finns, och under det kategori och arbetsplats. */}
      <div className="workplace">
        <h2>{issue.location}</h2>
        <small>
          {issue.categoryName} · {issue.workplaceName}
        </small>
      </div>

      {/* Statusen som en märkning. Klassen "status-Open" osv. ger den rätt färg i index.css. */}
      <div className="pills">
        <span className={`pill status-${issue.status}`}>{statusLabels[issue.status]}</span>
        {/* Svårighetsgraden bredvid statusen, som i wireframe V4. */}
        <SeverityPill severity={issue.severity} />
        {/* US-3.1: märket säger också hur många gånger platsen har loggats, t.ex. "3 gånger".
            Ett återkommande problem har alltid loggats minst två gånger, så ordet behöver ingen ental-form. */}
        {issue.isRecurring && <span className="pill">↻ Återkommande: {issue.timesLogged} gånger</span>}
      </div>

      {/* US-3.1, tredje kriteriet: vägen till de tidigare problemen. Länken öppnar arkivet med platsen som söktext.
          Arkivet visar stängda problem. Ett tidigare problem som fortfarande är öppet finns i listan över öppna problem. */}
      {issue.isRecurring && (
        <p className="empty">
          Samma plats och kategori har loggats {issue.timesLogged} gånger på 30 dagar.{' '}
          <Link className="text-link" to={archiveSearchPath(issue.workplaceId, issue.location)}>
            Se tidigare i arkivet
          </Link>
        </p>
      )}

      <p className="description">{issue.description}</p>

      <p className="empty">
        Loggad av {issue.createdByName}, {formatWhen(issue.createdAt)}
      </p>

      {/* Knappen "Rätta" (US-1.8). Den visas bara när API:t har svarat att den inloggade får rätta just nu:
          den som loggade, så länge skiftet pågår, eller skiftledaren. Ett stängt problem har aldrig knappen.
          Det är ingen spärr. Den som skriver adressen själv möter API:ts kontroll (MB-7). */}
      {issue.canCorrect && (
        <Link className="btn ghost" to={`/problem/${issue.id}/ratta`}>
          Rätta
        </Link>
      )}

      <div className="sec">Historik</div>

      {/* Historiken är en ordnad lista (<ol>), eftersom ordningen betyder något: äldst först. */}
      <ol className="history">
        {issue.history.map((item, index) => (
          // Historiken går bara att lägga till i och sorteras aldrig om, så radens plats duger som "key".
          <li key={index}>
            <time>{formatWhen(item.at)}</time>
            <span>
              {describeEvent(item)}
              {/* En rättning visar också vad som stod förut, så att inget försvinner utan spår (MB-7). */}
              {item.type === 'Corrected' && (
                <small className="previous">Stod förut: {describePrevious(item).join(' · ')}</small>
              )}
            </span>
          </li>
        ))}
      </ol>
    </>
  )
}

// En rad i historiken som text, som i wireframen: "Ida: loggade" eller "Ida: tekniker kallad".
// För en stängning står den nya statusen först, följd av vad som gjordes.
function describeEvent(item: IssueHistoryItem): string {
  if (item.type === 'Created') {
    return `${item.userName}: loggade`
  }

  // En rättning har ingen kommentar. Vad som stod förut visas på en egen rad under.
  if (item.type === 'Corrected') {
    return `${item.userName}: rättade`
  }

  if (item.type === 'Closed' && item.toStatus !== null) {
    return `${item.userName}: ${statusLabels[item.toStatus]} – ${item.comment ?? ''}`
  }

  return `${item.userName}: ${item.comment ?? ''}`
}

// Det som går att göra med ett öppet problem: kommentera (US-1.5) och, för skiftledaren, stänga (US-1.6).
// Ett och samma textfält används för båda, som i wireframe V4: texten blir en kommentar eller
// svaret på "Vad gjordes?", beroende på vilken knapp som trycks.
// "onChanged" är en funktion som vyn ovanför skickar in. Den anropas när något har sparats, eller när API:t
// säger att problemet har ändrats, och vyn hämtar då problemet igen.
function IssueActions({
  issue,
  canClose,
  onChanged,
}: {
  issue: IssueDetails
  canClose: boolean
  onChanged: () => void
}) {
  const { logout } = useAuth()

  // Det användaren har skrivit i fältet.
  const [text, setText] = useState('')

  // Sant medan ett anrop pågår. Då är fältet och knapparna avstängda, så att inget skickas två gånger.
  const [isSaving, setIsSaving] = useState(false)

  // Felet från API:t, t.ex. "Skriv vad som gjordes innan problemet stängs.", eller null när det inte finns något fel.
  const [error, setError] = useState<string | null>(null)

  // Kör ett anrop som ändrar problemet. Kommentera och stänga gör samma sak före och efter själva anropet,
  // så det gemensamma står här. "action" är anropet som ska göras.
  async function save(action: () => Promise<void>) {
    setIsSaving(true)
    setError(null)

    try {
      await action()

      // Sparat: fältet töms och vyn hämtar problemet igen.
      setText('')
      onChanged()
    } catch (caught: unknown) {
      if (caught instanceof ApiError && caught.status === 401) {
        logout()
        return
      }

      // 409 betyder att någon annan har ändrat problemet under tiden (US-1.6, fjärde kriteriet).
      // Vyn hämtar då problemet igen, så att det senaste läget syns ovanför. Texten i fältet ligger kvar,
      // och nästa försök skickar med den nya versionen.
      if (caught instanceof ApiError && caught.status === 409) {
        onChanged()
      }

      // Det användaren har skrivit ligger kvar i fältet, så att inget behöver skrivas om.
      setError(caught instanceof ApiError ? caught.message : 'Något gick fel. Försök igen om en stund.')
    } finally {
      // "finally" körs oavsett om det gick bra eller inte, så knapparna blir alltid tryckbara igen.
      setIsSaving(false)
    }
  }

  // Formuläret skickas när användaren trycker på "Lägg till kommentar".
  function handleComment(event: FormEvent) {
    // Hindrar webbläsaren från att ladda om sidan, som den annars gör när ett formulär skickas.
    event.preventDefault()

    // Texten skickas som den är. Det är API:t som avgör om den duger, även om den är tom (beslut 39).
    void save(() => addComment(issue.id, text))
  }

  // Stänger problemet med den status som knappen står för. Versionen är den som visas på sidan just nu.
  function handleClose(status: ClosingStatus) {
    void save(() => closeIssue(issue.id, status, text, issue.version))
  }

  return (
    <form className="form comment-form" onSubmit={handleComment} noValidate>
      <label>
        {canClose ? 'Kommentar, eller vad som gjordes (krävs för att stänga)' : 'Kommentar'}
        <textarea
          value={text}
          onChange={(event) => setText(event.target.value)}
          placeholder={canClose ? 't.ex. Bytte låscylinder' : 't.ex. Tekniker kallad'}
          rows={3}
          maxLength={1000}
          disabled={isSaving}
          aria-invalid={error !== null}
        />
      </label>

      {error && (
        <div className="error" role="alert">
          {error}
        </div>
      )}

      {/* type="submit" gör att knappen skickar formuläret, alltså anropar handleComment. */}
      <button className="btn ghost" type="submit" disabled={isSaving}>
        {isSaving ? 'Sparar…' : 'Lägg till kommentar'}
      </button>

      {/* Knapparna för att stänga finns bara för skiftledaren. type="button" gör att de inte skickar formuläret. */}
      {canClose ? (
        <>
          <button className="btn" type="button" disabled={isSaving} onClick={() => handleClose('Resolved')}>
            {statusLabels.Resolved}
          </button>
          <button
            className="btn ghost"
            type="button"
            disabled={isSaving}
            onClick={() => handleClose('CannotBeResolvedOnBoard')}
          >
            {statusLabels.CannotBeResolvedOnBoard}
          </button>
        </>
      ) : (
        <p className="empty">Bara skiftledaren kan stänga ett problem.</p>
      )}
    </form>
  )
}