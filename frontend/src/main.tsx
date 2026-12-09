import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { BrowserRouter } from 'react-router'
import './index.css'
import App from './App.tsx'
import { AuthProvider } from './auth/AuthProvider.tsx'

// Startpunkten för frontend, motsvarigheten till Program.cs i API:t.
// Här hämtas rutan <div id="root"> från index.html, och React får i uppdrag att rita appen i den.
// Utropstecknet efter getElementById(...) säger till TypeScript att rutan säkert finns.
// Komponenterna ligger i varandra, utifrån och in:
// - StrictMode är en hjälp under utveckling: React kör vissa saker två gånger för att hitta misstag.
// - BrowserRouter håller reda på adressen i webbläsaren, så att Routes i App kan välja vy.
// - AuthProvider håller reda på vem som är inloggad, så att alla komponenter kan läsa det.
createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <BrowserRouter>
      <AuthProvider>
        <App />
      </AuthProvider>
    </BrowserRouter>
  </StrictMode>,
)