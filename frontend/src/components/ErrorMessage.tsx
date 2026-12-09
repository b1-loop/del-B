// Det som komponenten tar emot utifrån.
type ErrorMessageProps = {
  // Texten som ska visas, t.ex. meddelandet från ett ApiError.
  message: string
  // Valfri: finns den visas knappen "Försök igen", som anropar funktionen.
  onRetry?: () => void
}

// Gemensam felvisning. Alla vyer visar fel på samma sätt: en röd ruta, och en knapp om det går att försöka igen.
export function ErrorMessage({ message, onRetry }: ErrorMessageProps) {
  return (
    // "<>...</>" är ett fragment: ett sätt att lämna tillbaka flera element utan en extra ruta runt dem.
    <>
      {/* role="alert" gör att en skärmläsare läser upp felet direkt när det dyker upp. */}
      <div className="error" role="alert">
        {message}
      </div>

      {onRetry && (
        <button className="btn" type="button" onClick={onRetry}>
          Försök igen
        </button>
      )}
    </>
  )
}