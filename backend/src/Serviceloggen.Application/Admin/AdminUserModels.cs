using Serviceloggen.Domain.Enums;

namespace Serviceloggen.Application.Admin;

// Det admin skickar in för att lägga in en användare (#85).
// Alla fält får saknas här ("?"), så att tjänsten kan svara med en tydlig svensk förklaring
// i stället för att anropet faller redan när det läses.
// Här finns inget lösenord. Det slumpas av API:t, så att admin aldrig väljer någon annans lösenord.
public record CreateUserRequest(string? EmployeeNumber, string? Name, UserRole? Role, int? WorkplaceId);

// En användare så som admin ser den i listan. Här finns varken lösenord eller hash:
// en läsmodell kan inte läcka ett fält som den inte har.
// WorkplaceName saknas för ruttansvarig och admin, som inte hör till en arbetsplats.
public record AdminUser(int Id, string EmployeeNumber, string Name, UserRole Role, string? WorkplaceName);

// Svaret när en användare har lagts in: användaren och det slumpade lösenordet.
// Det här är det enda stället där lösenordet finns i klartext. Det sparas inte och går inte att hämta igen.
public record CreatedUser(AdminUser User, string Password);

// En arbetsplats som går att välja i formuläret, fartyg eller terminal.
public record AdminWorkplace(int Id, string Name, WorkplaceType Type);
