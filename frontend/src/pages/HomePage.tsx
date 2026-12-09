import { useAuth } from '../auth/AuthContext.ts'
import { OpenIssues } from './OpenIssues.tsx'

// Startsidan efter inloggning. Den väljer vy efter vem som är inloggad (US-5.1):
// personal och skiftledare har en arbetsplats och ser dess öppna problem,
// ruttansvarig och admin har ingen arbetsplats och får en kort text.
// Det här valet är bara för att visa rätt sak. Vad var och en får se avgörs av API:t.
export function HomePage() {
  const { state, logout } = useAuth()

  // Sidan ligger bakom RequireAuth och visas därför bara för den som är inloggad.
  // Kontrollen finns för TypeScripts skull: efter den vet den att state.user finns.
  if (state.status !== 'loggedIn') {
    return null
  }

  const { user } = state

  return (
    <main className="screen">
      {user.workplaceId !== null ? (
        <OpenIssues workplaceId={user.workplaceId} />
      ) : (
        <p className="empty">
          {user.role === 'RouteManager'
            ? 'Vyn för ruttansvarig är inte byggd än.'
            : 'Ditt konto är inte kopplat till någon arbetsplats, så det finns inga problem att visa.'}
        </p>
      )}

      <button className="btn ghost" type="button" onClick={logout}>
        Logga ut
      </button>
    </main>
  )
}
