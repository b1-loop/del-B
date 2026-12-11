using System.Security.Cryptography;

namespace Serviceloggen.Application.Admin;

// Slumpar lösenordet som en ny användare får (#85).
// Klassen ligger i Application eftersom den är en del av användningsfallet och inte behöver något utifrån:
// slumpgeneratorn finns i .NET självt, så inget paket behövs.
public static class TemporaryPassword
{
    // Tecknen som lösenordet byggs av: små bokstäver och siffror, utan dem som är lätta att blanda ihop
    // när någon läser av en skärm och skriver av (i, l, o, 0 och 1). Det är samma tecken som i koden till passagerarsidan.
    public const string Alphabet = "abcdefghjkmnpqrstuvwxyz23456789";

    // Fyra grupper om fyra tecken, t.ex. "k7mp-x2nd-hq4w-9bte". Strecken gör det lättare att läsa av och skriva in.
    public const int Groups = 4;
    public const int GroupLength = 4;

    // Skapar ett nytt lösenord. 16 slumpade tecken ur 31 möjliga ger ungefär 79 bitar,
    // alltså långt fler möjligheter än någon kan pröva sig igenom, särskilt när fem fel låser kontot (MB-6).
    public static string Generate()
    {
        var groups = new string[Groups];

        for (var group = 0; group < Groups; group++)
        {
            // RandomNumberGenerator är den slump som är gjord för hemligheter. Den vanliga Random går att förutse
            // och får aldrig användas till lösenord. GetString väljer varje tecken med lika stor chans.
            groups[group] = RandomNumberGenerator.GetString(Alphabet, GroupLength);
        }

        return string.Join('-', groups);
    }
}
