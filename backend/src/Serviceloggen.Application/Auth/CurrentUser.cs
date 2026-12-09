using Serviceloggen.Domain.Enums;

namespace Serviceloggen.Application.Auth;

// Den som gör anropet, så som användningsfallen behöver känna till hen: vem, vilken roll och vilken arbetsplats.
// API:t skapar objektet från uppgifterna i token och skickar in det i varje användningsfall
// som behöver kontrollera behörighet. Application behöver därför inte veta något om HTTP eller JWT,
// och ett enhetstest kan skapa en CurrentUser direkt, utan inloggning.
// Det här är inte entiteten User: här finns varken lösenordshash eller uppgifter om låsning.
public record CurrentUser(
    // Användarens id i databasen.
    int Id,
    // Rollen, som avgör vad användaren får göra enligt behörighetsmatrisen.
    UserRole Role,
    // Arbetsplatsen användaren hör till. Saknas för ruttansvarig och admin.
    int? WorkplaceId);
