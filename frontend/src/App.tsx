// App är appens yttersta komponent. Allt annat ritas inuti den.
// En komponent är en funktion som lämnar tillbaka det som ska visas, skrivet i JSX:
// det ser ut som HTML men ligger i TypeScript-koden. "className" är JSX:s namn på HTML:s "class".
function App() {
  return (
    <div className="app">
      {/* Sidhuvudet från prototypen: appens namn och en mindre rad under. */}
      <header className="bar">
        <h1>Serviceloggen</h1>
        <small>Service- och komfortproblem ombord och i hamn</small>
      </header>

      {/* Här kommer vyerna att visas. Just nu en platshållare tills inloggningen är byggd. */}
      <main className="screen">
        <div className="sec">Under uppbyggnad</div>
        <p>Appen har startat. Inloggningen byggs i nästa steg.</p>
      </main>
    </div>
  )
}

// "export default" gör komponenten tillgänglig för andra filer. main.tsx importerar den.
export default App