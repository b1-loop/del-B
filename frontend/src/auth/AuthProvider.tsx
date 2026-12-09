import { useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import { getCurrentUser, login as loginRequest } from '../api/auth.ts'
import { ApiError } from '../api/client.ts'
import { AuthContext } from './AuthContext.ts'
import type { AuthState } from './AuthContext.ts'
import { clearToken, getToken, saveToken } from './tokenStorage.ts'

// Håller reda på vem som är inloggad och delar det med alla komponenter inuti (se AuthContext.ts).
// Komponenten läggs runt hela appen i main.tsx. "children" är det som ligger inuti den.
export function AuthProvider({ children }: { children: ReactNode }) {
  // Finns det en token när appen startar vet vi ännu inte om den gäller. Då börjar vi i "loading".
  // Funktionen i useState körs bara första gången komponenten ritas.
  const [state, setState] = useState<AuthState>(() =>
    getToken() ? { status: 'loading' } : { status: 'loggedOut' },
  )

  // Ett tal som ökas när användaren trycker på "Försök igen". Det får useEffect nedan att köras om.
  const [attempt, setAttempt] = useState(0)

  // useEffect kör koden efter att komponenten har ritats: när appen startar, och igen när "attempt" ändras.
  // Här frågar vi API:t vem den sparade token tillhör, så att inloggningen överlever en omladdning av sidan.
  useEffect(() => {
    // Utan token finns inget att fråga om.
    if (!getToken()) {
      return
    }

    // Sätts till true om komponenten försvinner innan svaret kommer. Då ska svaret inte användas.
    // Under utveckling kör React dessutom varje effekt två gånger (StrictMode), och flaggan gör
    // att bara det senaste svaret räknas.
    let cancelled = false

    getCurrentUser()
      .then((user) => {
        if (!cancelled) setState({ status: 'loggedIn', user })
      })
      .catch((caught: unknown) => {
        if (cancelled) return

        if (caught instanceof ApiError && caught.status === 401) {
          // Token har gått ut eller är ogiltig. Den tas bort, och inloggningen visas.
          clearToken()
          setState({ status: 'loggedOut' })
        } else {
          // API:t gick inte att nå. Token behålls, så att "Försök igen" kan lyckas när nätet är tillbaka.
          const message = caught instanceof ApiError ? caught.message : 'Något gick fel. Försök igen om en stund.'
          setState({ status: 'error', message })
        }
      })

    // Det som lämnas tillbaka är en städfunktion. React anropar den när effekten inte längre gäller.
    return () => {
      cancelled = true
    }
  }, [attempt])

  // Skydd mot webbläsarens bakåt-cache. När man går bakåt till en sida som laddats tidigare kan webbläsaren
  // plocka fram en fryst kopia ur minnet i stället för att rita om den. Efter en utloggning hade bakåtknappen
  // då kunnat visa den förra användarens skärm. Händelsen "pageshow" skickas när en sida visas,
  // och "persisted" är sant just när den kommer ur den cachen. Saknas token då sätts läget till utloggad.
  // Den tomma listan sist betyder att effekten bara körs en gång, när appen startar.
  useEffect(() => {
    function handlePageShow(event: PageTransitionEvent) {
      if (event.persisted && !getToken()) {
        setState({ status: 'loggedOut' })
      }
    }

    window.addEventListener('pageshow', handlePageShow)

    // Städfunktionen tar bort lyssnaren när komponenten försvinner.
    return () => window.removeEventListener('pageshow', handlePageShow)
  }, [])

  // Loggar in: hämtar en token, sparar den och frågar sedan API:t vem vi är.
  // Användaren hämtas från /auth/me även här, så att uppgifterna kommer från samma ställe som vid en omladdning.
  // Går något fel kastas felet vidare till inloggningsvyn, som visar det.
  async function login(employeeNumber: string, password: string) {
    const result = await loginRequest(employeeNumber, password)
    saveToken(result.accessToken)

    try {
      const user = await getCurrentUser()
      setState({ status: 'loggedIn', user })
    } catch (caught) {
      // Kunde vi inte hämta användaren ska vi inte lämna kvar en token som appen inte vet vems den är.
      clearToken()
      throw caught
    }
  }

  // Loggar ut: token tas bort ur webbläsaren. Servern behöver inte få veta, eftersom den inte sparar några token.
  function logout() {
    clearToken()
    setState({ status: 'loggedOut' })
  }

  function retry() {
    setState({ status: 'loading' })
    setAttempt((current) => current + 1)
  }

  // Allt inuti <AuthContext> kan läsa värdet med useAuth().
  return <AuthContext value={{ state, login, logout, retry }}>{children}</AuthContext>
}