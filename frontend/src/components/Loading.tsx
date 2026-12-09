// Gemensam laddningsvisning. Alla vyer som väntar på API:t använder den, så att det ser likadant ut överallt.
// "text" är valfri: utan den visas "Laddar…".
export function Loading({ text = 'Laddar…' }: { text?: string }) {
  // role="status" gör att en skärmläsare säger att något pågår, utan att avbryta användaren.
  return (
    <p className="loading" role="status">
      {text}
    </p>
  )
}