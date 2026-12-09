namespace Serviceloggen.Application.Abstractions;

// Ett kontrakt för att hasha och kontrollera lösenord.
// Gränssnittet ligger i Application, eftersom inloggningen behöver kunna kontrollera ett lösenord
// utan att veta vilken algoritm som används. Klassen som gör jobbet ligger i Infrastructure.
// "interface" betyder att här bara står VAD som ska gå att göra, inte HUR.
public interface IPasswordHasher
{
    // Räknar ut en hash av lösenordet. Det är hashen som sparas i databasen, aldrig lösenordet.
    string Hash(string password);

    // Kontrollerar om lösenordet stämmer med en sparad hash. Svarar sant eller falskt.
    bool Verify(string passwordHash, string password);
}
