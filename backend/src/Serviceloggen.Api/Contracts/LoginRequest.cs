using System.ComponentModel.DataAnnotations;

namespace Serviceloggen.Api.Contracts;

// Det som appen skickar till POST /api/auth/login (en DTO för inkommande data).
// Klassen ligger i Api, eftersom den beskriver hur HTTP-anropet ser ut.
// Attributen inom hakparentes är valideringsregler. Bryter anropet mot en av dem svarar ASP.NET
// med 400 och felmeddelandet, innan controllerns metod körs.
public class LoginRequest
{
    // Anställningsnumret. Maxlängden hindrar orimligt långa texter från att nå databasen.
    [Required(ErrorMessage = "Anställningsnummer måste anges.")]
    [StringLength(20, ErrorMessage = "Anställningsnumret får vara högst 20 tecken.")]
    public string? EmployeeNumber { get; set; }

    // Lösenordet. Maxlängden finns för att hashning är tungt arbete:
    // utan gräns hade någon kunnat belasta servern genom att skicka enorma lösenord.
    [Required(ErrorMessage = "Lösenord måste anges.")]
    [StringLength(200, ErrorMessage = "Lösenordet får vara högst 200 tecken.")]
    public string? Password { get; set; }
}
