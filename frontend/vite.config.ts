import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// Inställningar för Vite, verktyget som kör utvecklingsservern och bygger appen.
// https://vite.dev/config/
export default defineConfig({
  // Lär Vite att förstå React-filer (.tsx).
  plugins: [react()],

  server: {
    // Proxy: anrop som börjar med /api skickas vidare till API:t, som lyssnar på port 5205.
    // Webbläsaren pratar då bara med utvecklingsservern (port 5173) och märker aldrig
    // att API:t ligger på en annan port. Därför behövs inga CORS-inställningar under utveckling.
    // Gäller bara "npm run dev". I drift finns ingen Vite-server.
    proxy: {
      '/api': 'http://localhost:5205',
    },
  },
})