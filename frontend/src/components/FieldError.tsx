// Felen för ett fält i ett formulär, direkt under fältet. Ritar ingenting om fältet inte har några fel.
// Formulären "Logga problem" och "Rätta problem" använder samma komponent.
// role="alert" gör att en skärmläsare läser upp felet när det dyker upp.
export function FieldError({ messages }: { messages: string[] | undefined }) {
  if (!messages || messages.length === 0) {
    return null
  }

  return (
    <span className="field-error" role="alert">
      {messages.join(' ')}
    </span>
  )
}