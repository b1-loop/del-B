import { Navigate, Outlet } from 'react-router'
import { ErrorMessage } from '../components/ErrorMessage.tsx'
import { Loading } from '../components/Loading.tsx'
import { useAuth } from './AuthContext.ts'

// Vakten åt andra hållet: för vyer som bara är till för den som inte är inloggad, alltså inloggningen.
// Den som redan är inloggad och går till /login skickas till startsidan.
// Det är också så bytet av vy sker efter en lyckad inloggning: läget blir "loggedIn", och vakten skickar vidare.
export function GuestOnly() {
  const { state, retry } = useAuth()

  if (state.status === 'loading') {
    return (
      <main className="screen">
        <Loading />
      </main>
    )
  }

  if (state.status === 'error') {
    return (
      <main className="screen">
        <ErrorMessage message={state.message} onRetry={retry} />
      </main>
    )
  }

  if (state.status === 'loggedIn') {
    return <Navigate to="/" replace />
  }

  return <Outlet />
}