// Sparar token (JWT) i webbläsaren mellan sidladdningar.
// Bara den här filen vet var token ligger. Resten av appen anropar funktionerna nedan,
// så om vi byter lagringsplats behöver bara den här filen ändras.
//
// sessionStorage är webbläsarens lagring för en enskild flik (beslut 28):
// token finns kvar när sidan laddas om men försvinner när fliken stängs.
// Den sparas aldrig i databasen. API:t skapar den vid inloggning och kontrollerar sedan bara signaturen.

// Nyckeln som värdet sparas under. Prefixet gör att den inte krockar med andra appar på samma adress.
const TOKEN_KEY = 'serviceloggen.token'

// Lämnar den sparade token, eller null om ingen är inloggad.
export function getToken(): string | null {
  return sessionStorage.getItem(TOKEN_KEY)
}

// Sparar token efter en lyckad inloggning.
export function saveToken(token: string): void {
  sessionStorage.setItem(TOKEN_KEY, token)
}

// Tar bort token vid utloggning, eller när API:t säger att den inte längre gäller.
export function clearToken(): void {
  sessionStorage.removeItem(TOKEN_KEY)
}