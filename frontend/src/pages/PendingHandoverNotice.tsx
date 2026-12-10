import { useEffect, useState } from 'react'
import { Link } from 'react-router'
import { getPendingHandovers } from '../api/handovers.ts'

// En ruta överst på skiftledarens startsida som säger att en överlämning väntar på kvittering
// (UC-4 steg 1: "Skiftledaren loggar in och ser att det finns en ny överlämning").
// Rutan ritas bara om något väntar. Annars tar den ingen plats alls.
export function PendingHandoverNotice() {
  // Hur många överlämningar som väntar. 0 tills svaret har kommit.
  const [count, setCount] = useState(0)

  useEffect(() => {
    // Sätts till true om vyn försvinner innan svaret kommer. Då ska svaret inte användas.
    let cancelled = false

    getPendingHandovers()
      .then((pending) => {
        if (!cancelled) setCount(pending.length)
      })
      .catch(() => {
        // Ett fel här visas inte. Rutan är en påminnelse och inte sidans huvudsak, och ett fel i den ska inte
        // skymma listan över öppna problem. Är servern nere eller token för gammal visar listan under det ändå.
        // Överlämningen går fortfarande att nå från knappen "Överlämning".
      })

    return () => {
      cancelled = true
    }
  }, [])

  if (count === 0) {
    return null
  }

  return (
    // Hela rutan är en länk till sidan Överlämning, där överlämningen kan läsas och kvitteras.
    <Link className="notice notice-link" to="/overlamning">
      {count === 1 ? 'Du har en överlämning att kvittera.' : `Du har ${count} överlämningar att kvittera.`} Visa ›
    </Link>
  )
}
