import { roleLabels } from './api/auth.ts'
import { useAuth } from './auth/AuthContext.ts'
import { LoginPage } from './pages/LoginPage.tsx'

// App är appens yttersta komponent. Den ritar sidhuvudet och väljer vy efter inloggningsläget.
// En komponent är en funktion som lämnar tillbaka det som ska visas, skrivet i JSX:
// det ser ut som HTML men ligger i TypeScript-koden. "className" är JSX:s namn på HTML:s "class".
function App() {
  // Inloggningsläget läses från context. App äger det inte längre själv.
  const { state, logout, retry } = useAuth()

  return (
    <div className="app">
      {/* Sidhuvudet från prototypen: appens namn och en mindre rad under. */}
      <header className="bar">
        <h1>Serviceloggen</h1>
        <small>
          {state.status === 'loggedIn'
            ? `${state.user.name} · ${roleLabels[state.user.role]}`
            : 'Service- och komfortproblem ombord och i hamn'}
        </small>
      </header>

      {/* Laddningsläge: appen frågar API:t vem den sparade token tillhör.
          role="status" gör att en skärmläsare säger att något pågår. */}
      {state.status === 'loading' && (
        <main className="screen">
          <p role="status">Laddar…</p>
        </main>
      )}

      {/* Felläge: API:t gick inte att nå vid start. Användaren kan försöka igen utan att logga in på nytt. */}
      {state.status === 'error' && (
        <main className="screen">
          <div className="error" role="alert">
            {state.message}
          </div>
          <button className="btn" type="button" onClick={retry}>
            Försök igen
          </button>
        </main>
      )}

      {state.status === 'loggedOut' && <LoginPage />}

      {/* Inloggad: en tillfällig vy som visar att inloggningen fungerade.
          Den byts mot den riktiga startvyn (öppna problem) när den är byggd. */}
      {state.status === 'loggedIn' && (
        <main className="screen">
          <div className="sec">Inloggad</div>
          <p>
            Du är inloggad som {state.user.name} ({roleLabels[state.user.role]}).
          </p>
          <button className="btn ghost" type="button" onClick={logout}>
            Logga ut
          </button>
        </main>
      )}
    </div>
  )
}

// "export default" gör komponenten tillgänglig för andra filer. main.tsx importerar den.
export default App