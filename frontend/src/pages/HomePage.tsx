import { roleLabels } from '../api/auth.ts'
import { useAuth } from '../auth/AuthContext.ts'

// Startsidan efter inloggning. Just nu en tillfällig vy som visar att inloggningen fungerade.
// Den byts mot den riktiga startvyn, öppna problem på användarens arbetsplats (US-1.4).
export function HomePage() {
  const { state, logout } = useAuth()

  // Sidan ligger bakom RequireAuth och visas därför bara för den som är inloggad.
  // Kontrollen finns för TypeScripts skull: efter den vet den att state.user finns.
  if (state.status !== 'loggedIn') {
    return null
  }

  return (
    <main className="screen">
      <div className="sec">Inloggad</div>
      <p>
        Du är inloggad som {state.user.name} ({roleLabels[state.user.role]}).
      </p>
      <button className="btn ghost" type="button" onClick={logout}>
        Logga ut
      </button>
    </main>
  )
}