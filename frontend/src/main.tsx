import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import './index.css'
import App from './App.tsx'
import { AuthProvider } from './auth/AuthProvider.tsx'

// Startpunkten för frontend, motsvarigheten till Program.cs i API:t.
// Här hämtas rutan <div id="root"> från index.html, och React får i uppdrag att rita appen i den.
// Utropstecknet efter getElementById(...) säger till TypeScript att rutan säkert finns.
// StrictMode är en hjälp under utveckling: React kör vissa saker två gånger för att hitta misstag.
// Det påverkar inte den byggda appen.
// AuthProvider ligger runt App, så att alla komponenter kan läsa vem som är inloggad.
createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <AuthProvider>
      <App />
    </AuthProvider>
  </StrictMode>,
)