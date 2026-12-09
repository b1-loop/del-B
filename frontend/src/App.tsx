import { useState } from 'react'
import { roleLabels } from './api/auth.ts'
import type { LoginResult } from './api/auth.ts'
import { clearToken } from './auth/tokenStorage.ts'
import { LoginPage } from './pages/LoginPage.tsx'

// App är appens yttersta komponent. Allt annat ritas inuti den.
// En komponent är en funktion som lämnar tillbaka det som ska visas, skrivet i JSX:
// det ser ut som HTML men ligger i TypeScript-koden. "className" är JSX:s namn på HTML:s "class".
function App() {
  // Vem som är inloggad, eller null om ingen är det. App äger den uppgiften,
  // eftersom den avgör vilken vy som visas.
  const [user, setUser] = useState<LoginResult | null>(null)

  // Loggar ut: token tas bort ur webbläsaren, och appen visar inloggningen igen.
  function handleLogout() {
    clearToken()
    setUser(null)
  }

  return (
    <div className="app">
      {/* Sidhuvudet från prototypen: appens namn och en mindre rad under. */}
      <header className="bar">
        <h1>Serviceloggen</h1>
        <small>{user ? `${user.name} · ${roleLabels[user.role]}` : 'Service- och komfortproblem ombord och i hamn'}</small>
      </header>

      {/* Ingen inloggad: visa inloggningen. setUser skickas in som onLoggedIn,
          så när LoginPage anropar den med resultatet ritas App om med den inloggade användaren. */}
      {!user && <LoginPage onLoggedIn={setUser} />}

      {/* Inloggad: en tillfällig vy som visar att inloggningen fungerade.
          Den byts mot den riktiga startvyn (öppna problem) när den är byggd. */}
      {user && (
        <main className="screen">
          <div className="sec">Inloggad</div>
          <p>
            Du är inloggad som {user.name} ({roleLabels[user.role]}).
          </p>
          <button className="btn ghost" type="button" onClick={handleLogout}>
            Logga ut
          </button>
        </main>
      )}
    </div>
  )
}

// "export default" gör komponenten tillgänglig för andra filer. main.tsx importerar den.
export default App