import { Navigate, Outlet } from 'react-router'
import { ErrorMessage } from '../components/ErrorMessage.tsx'
import { Loading } from '../components/Loading.tsx'
import { useAuth } from './AuthContext.ts'

// Vakten för skyddade vyer. Alla adresser som ligger under den i App.tsx kräver inloggning.
// Det här är bara för användarens skull: den som inte är inloggad ska hamna på inloggningen
// i stället för på en tom sida. Det riktiga skyddet finns i API:t, som kontrollerar token
// i varje anrop. Den som går förbi vakten här får ändå ingen data.
export function RequireAuth() {
  const { state, retry } = useAuth()

  // Appen frågar fortfarande API:t vem som är inloggad. Vänta, så att inloggningen inte blinkar förbi.
  if (state.status === 'loading') {
    return (
      <main className="screen">
        <Loading />
      </main>
    )
  }

  // API:t gick inte att nå vid start.
  if (state.status === 'error') {
    return (
      <main className="screen">
        <ErrorMessage message={state.message} onRetry={retry} />
      </main>
    )
  }

  // Inte inloggad: skicka till inloggningen. "replace" gör att den skyddade adressen inte läggs
  // i webbläsarens historik, så att bakåtknappen inte leder tillbaka hit i en ändlös slinga.
  if (state.status === 'loggedOut') {
    return <Navigate to="/login" replace />
  }

  // Inloggad: rita den vy som adressen pekar på. <Outlet /> är platsen där den hamnar.
  return <Outlet />
}