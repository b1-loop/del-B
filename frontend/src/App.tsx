import { Navigate, Route, Routes, useMatch } from 'react-router'
import { roleLabels } from './api/auth.ts'
import { useAuth } from './auth/AuthContext.ts'
import { GuestOnly } from './auth/GuestOnly.tsx'
import { RequireAuth } from './auth/RequireAuth.tsx'
import { AdminUsersPage } from './pages/AdminUsersPage.tsx'
import { ArchivePage } from './pages/ArchivePage.tsx'
import { CorrectIssuePage } from './pages/CorrectIssuePage.tsx'
import { HandoverPage } from './pages/HandoverPage.tsx'
import { HomePage } from './pages/HomePage.tsx'
import { IssuePage } from './pages/IssuePage.tsx'
import { LogIssuePage } from './pages/LogIssuePage.tsx'
import { LoginPage } from './pages/LoginPage.tsx'
import { MessagePage } from './pages/MessagePage.tsx'
import { PassengerPage } from './pages/PassengerPage.tsx'
import { PatternsPage } from './pages/PatternsPage.tsx'
import { WorkplacePage } from './pages/WorkplacePage.tsx'

// App är appens yttersta komponent. Den ritar sidhuvudet, som är detsamma på alla sidor,
// och bestämmer vilken vy som hör till vilken adress.
function App() {
  const { state, logout } = useAuth()

  // useMatch svarar på om adressen i webbläsaren stämmer med mönstret. Värdet är null när den inte gör det.
  // Passagerarsidan är till för resenärer och får ett eget, neutralt sidhuvud:
  // personalens verktyg ska inte presentera sig för dem, och där finns inget att logga ut från.
  const isPassengerPage = useMatch('/resa/:code') !== null

  return (
    <div className="app">
      {/* Sidhuvudet från prototypen: appens namn, och under det vem som är inloggad. */}
      {isPassengerPage ? (
        <header className="bar">
          <div>
            <h1>Meddelanden ombord</h1>
            <small>Information till dig som reser</small>
          </div>
        </header>
      ) : (
        <header className="bar">
          <div>
            <h1>Serviceloggen</h1>
            <small>
              {state.status === 'loggedIn'
                ? `${state.user.name} · ${roleLabels[state.user.role]}`
                : 'Service- och komfortproblem ombord och i hamn'}
            </small>
          </div>

          {/* Utloggningen ligger i sidhuvudet, så att den finns på alla sidor och inte bara på startsidan.
              Den visas bara för den som är inloggad. */}
          {state.status === 'loggedIn' && (
            <button className="btn ghost small" type="button" onClick={logout}>
              Logga ut
            </button>
          )}
        </header>
      )}

      {/* Routes jämför adressen i webbläsaren med varje Route och ritar den som stämmer.
          En Route utan "path" är en vakt: den ritas först och avgör om vyerna inuti får visas. */}
      <Routes>
        {/* Bara för den som inte är inloggad. */}
        <Route element={<GuestOnly />}>
          <Route path="/login" element={<LoginPage />} />
        </Route>

        {/* Passagerarsidan (US-4.2). Den ligger utanför båda vakterna: den kräver ingen inloggning,
            och den som råkar vara inloggad får också se den ("Se som passagerare"). */}
        <Route path="/resa/:code" element={<PassengerPage />} />

        {/* Kräver inloggning. Nya skyddade vyer läggs till här. */}
        <Route element={<RequireAuth />}>
          <Route path="/" element={<HomePage />} />
          {/* ":id" är en parameter: /arbetsplatser/2 ger sidan värdet 2. */}
          <Route path="/arbetsplatser/:id" element={<WorkplacePage />} />
          {/* Arkivet: sökning bland arbetsplatsens stängda problem (US-3.3). */}
          <Route path="/arbetsplatser/:id/arkiv" element={<ArchivePage />} />
          {/* Ett enskilt problem med historik. Korten i listan över öppna problem länkar hit. */}
          <Route path="/problem/:id" element={<IssuePage />} />
          {/* Formuläret för att rätta ett problem (US-1.8). API:t avgör vem som får rätta. */}
          <Route path="/problem/:id/ratta" element={<CorrectIssuePage />} />
          {/* Formuläret för att logga ett nytt problem på den egna arbetsplatsen. */}
          <Route path="/logga" element={<LogIssuePage />} />
          {/* Skiftledarens överlämning till nästa skift. API:t nekar alla andra roller. */}
          <Route path="/overlamning" element={<HandoverPage />} />
          {/* Skiftledarens meddelande till passagerarna på den pågående avgången (US-4.1). API:t nekar alla andra roller. */}
          <Route path="/meddelande" element={<MessagePage />} />
          <Route path="/anvandare" element={<AdminUsersPage />} />
          {/* Ruttansvarigs mönstervy för en rutt (US-3.2). API:t nekar alla som inte ansvarar för rutten. */}
          <Route path="/rutter/:id/monster" element={<PatternsPage />} />
        </Route>

        {/* Alla andra adresser skickas till startsidan, som i sin tur skickar utloggade till inloggningen. */}
        <Route path="*" element={<Navigate to="/" replace />} />
      </Routes>
    </div>
  )
}

// "export default" gör komponenten tillgänglig för andra filer. main.tsx importerar den.
export default App