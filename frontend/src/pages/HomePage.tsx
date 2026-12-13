import { Link } from 'react-router'
import { useAuth } from '../auth/AuthContext.ts'
import { AdminDepartures } from './AdminDepartures.tsx'
import { ManagedWorkplaces } from './ManagedWorkplaces.tsx'
import { OpenIssues } from './OpenIssues.tsx'
import { PendingHandoverNotice } from './PendingHandoverNotice.tsx'

// Startsidan efter inloggning. Den väljer vy efter vem som är inloggad (US-5.1):
// personal och skiftledare har en arbetsplats och ser dess öppna problem,
// ruttansvarig ser arbetsplatserna på sina rutter, och admin ser alla arbetsplatser och avgångarna, kan lägga in nya avgångar
// och har en länk till användarna.
// Det här valet är bara för att visa rätt sak. Vad var och en får se avgörs av API:t.
export function HomePage() {
  const { state } = useAuth()

  // Sidan ligger bakom RequireAuth och visas därför bara för den som är inloggad.
  // Kontrollen finns för TypeScripts skull: efter den vet den att state.user finns.
  if (state.status !== 'loggedIn') {
    return null
  }

  const { user } = state

  return (
    <main className="screen">
      {user.workplaceId !== null ? (
        // Personal och skiftledare: de öppna problemen på den egna arbetsplatsen,
        // och knappen för att logga ett nytt. Knappen finns bara här, inte i ruttansvarigs vyer,
        // eftersom ruttansvarig inte får logga. Det är för att inte visa något som ändå nekas av API:t.
        <>
          {/* Bara skiftledare kvitterar överlämningar (US-2.2). Rutan ritas inte för personalen,
              så att deras startsida inte gör ett anrop som API:t ändå svarar 403 på. */}
          {user.role === 'ShiftLeader' && <PendingHandoverNotice />}

          <OpenIssues workplaceId={user.workplaceId} />
          <Link className="btn" to="/logga">
            + Logga problem
          </Link>

          {/* Bara skiftledaren lämnar över skiftet (US-2.1). Knappen visas inte för personalen,
              för att inte visa något som ändå nekas. Det är API:t som avgör: personal som skriver adressen får 403. */}
          {user.role === 'ShiftLeader' && (
            <Link className="btn ghost" to="/overlamning">
              Överlämning
            </Link>
          )}

          {/* Bara skiftledaren skickar meddelanden till passagerarna (US-4.1, KF-1). Samma tanke som ovan:
              knappen visas inte för personalen, och API:t svarar 403 om de ändå försöker (MB-5). */}
          {user.role === 'ShiftLeader' && (
            <Link className="btn ghost" to="/meddelande">
              Meddelande till passagerare
            </Link>
          )}

          {/* Arkivet med arbetsplatsens stängda problem (US-3.3, wireframe V2). Både personal och skiftledare får söka. */}
          <Link className="btn ghost" to={`/arbetsplatser/${user.workplaceId}/arkiv`}>
            Arkiv
          </Link>
        </>
      ) : user.role === 'RouteManager' ? (
        // Ruttansvarig: listan över arbetsplatserna på de egna rutterna (beslut 30).
        <ManagedWorkplaces scope="managed" />
      ) : user.role === 'Admin' ? (
        // Admin: lägger in avgångar (#49) och användare (#85), och får läsa problemen på alla arbetsplatser (#87, beslut 92).
        // Länken till användarna ligger först och arbetsplatserna före avgångarna, eftersom listan över avgångar kan bli lång.
        <>
          <Link className="btn ghost" to="/anvandare">
            Användare
          </Link>
          <ManagedWorkplaces scope="all" />
          <AdminDepartures />
        </>
      ) : (
        // Hit kommer ingen med dagens roller. Raden finns kvar som skydd om ett konto skulle sakna både arbetsplats och känd roll.
        <p className="empty">Ditt konto är inte kopplat till någon arbetsplats, så det finns inga problem att visa.</p>
      )}
    </main>
  )
}
