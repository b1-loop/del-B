namespace Serviceloggen.Domain.Exceptions;

// Felet som kastas när en verksamhetsregel bryts, alltså en regel som kommer från kunden.
// Exempel: en kategori får inte heta "Säkerhet", och ett problem kan inte stängas utan kommentar.
// Det finns som en egen klass för att API:t ska kunna känna igen sådana fel
// och svara med 400 och regelns text, till skillnad från oväntade programfel.
// ": Exception" betyder att klassen ärver från .NET:s vanliga felklass och därför går att kasta.
public class DomainException : Exception
{
    // Tar emot en text som förklarar vilken regel som bröts, skriven så att användaren kan förstå den.
    // ": base(message)" skickar texten vidare till Exception, som sparar den i egenskapen Message.
    public DomainException(string message) : base(message)
    {
    }
}
