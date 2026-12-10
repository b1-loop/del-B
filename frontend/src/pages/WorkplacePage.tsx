import { Link, Navigate, useParams } from 'react-router'
import { OpenIssues } from './OpenIssues.tsx'

// Sidan på adressen /arbetsplatser/:id. Den visar de öppna problemen på arbetsplatsen med det id:t.
// Ruttansvarig kommer hit från sin lista över arbetsplatser (US-5.2).
// Vem som helst som är inloggad kan skriva vilken siffra som helst i adressen. Det är inget problem:
// API:t svarar 403 för en arbetsplats användaren inte får se, och OpenIssues visar då felet (MB-3).
export function WorkplacePage() {
  // useParams läser parametrarna i adressen. Värdet är alltid text, eller saknas.
  const { id } = useParams()

  // Gör om texten till ett tal. Number('2') blir 2, medan Number('abc') blir NaN ("inte ett tal").
  const workplaceId = Number(id)

  // En adress som inte innehåller ett positivt heltal kan inte vara en arbetsplats. Då skickas användaren till startsidan
  // i stället för att API:t anropas med något det ändå inte hittar.
  if (!Number.isInteger(workplaceId) || workplaceId <= 0) {
    return <Navigate to="/" replace />
  }

  return (
    <main className="screen">
      <Link className="back" to="/">
        ‹ Tillbaka
      </Link>

      {/* "key" gör att React bygger upp vyn på nytt om id i adressen byts,
          så att förra arbetsplatsens problem inte blinkar förbi medan de nya hämtas. */}
      <OpenIssues key={workplaceId} workplaceId={workplaceId} />

      {/* Ruttansvarig får söka i arkivet för arbetsplatserna på sin rutt (US-3.3, behörighetsmatrisen).
          Får användaren inte se arbetsplatsen visar arkivet samma 403 som listan ovan. */}
      <Link className="btn ghost" to={`/arbetsplatser/${workplaceId}/arkiv`}>
        Arkiv
      </Link>
    </main>
  )
}
