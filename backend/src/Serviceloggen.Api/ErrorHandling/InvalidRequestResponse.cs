using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;

namespace Serviceloggen.Api.ErrorHandling;

// Bygger svaret när ett anrop stoppas redan i modellbindningen, alltså innan controllerns metod körs.
// Utan den här klassen svarar ASP.NET med sitt eget standardsvar: på engelska, och med namn på interna
// klasser och var i texten tolkningen gick fel. Det hittades i säkerhetsgenomgången (docs/sakerhet).
// Klassen ligger i Api, eftersom den handlar om hur ett HTTP-anrop tolkas och inte om någon regel i verksamheten.
public static class InvalidRequestResponse
{
    // Skapar 400-svaret. ASP.NET anropar metoden med allt som gick fel samlat i context.ModelState.
    public static IActionResult Create(ActionContext context)
    {
        var problemDetailsFactory = context.HttpContext.RequestServices.GetRequiredService<ProblemDetailsFactory>();

        // Namnen på metodens parametrar, t.ex. "request" för kroppen och "from" för en frågeparameter.
        var parameterNames = context.ActionDescriptor.Parameters.Select(parameter => parameter.Name).ToHashSet();

        // Två sorters fel kan ligga i ModelState:
        // 1. Anropet gick inte att läsa: trasig JSON, text där ett tal ska stå, tom kropp, ett datum som inte är ett datum.
        //    De felen ligger under en tom nyckel, en nyckel som börjar med "$" (en plats i JSON-texten)
        //    eller under parameterns eget namn. Texterna skrivs av ASP.NET och ska inte lämnas ut.
        // 2. Anropet gick att läsa, men ett fält bryter mot en regel som vi själva har skrivit
        //    med ett attribut, t.ex. [Required(ErrorMessage = "Lösenord måste anges.")]. De texterna är våra och får visas.
        var couldNotBeRead = context.ModelState
            .Where(entry => entry.Value is { Errors.Count: > 0 })
            .Any(entry => entry.Key.Length == 0 || entry.Key.StartsWith('$') || parameterNames.Contains(entry.Key));

        ProblemDetails problem = couldNotBeRead
            // Fall 1: en allmän text, utan detaljer. Den som skickar ett trasigt anrop behöver inte veta hur insidan ser ut.
            ? problemDetailsFactory.CreateProblemDetails(
                context.HttpContext,
                StatusCodes.Status400BadRequest,
                title: "Anropet gick inte att läsa",
                detail: "Kontrollera att uppgifterna har rätt format och försök igen.")
            // Fall 2: felen per fält, så att appen kan visa dem vid rätt fält. Samma rubrik och text som för de fel
            // som FluentValidation hittar (se ApiExceptionHandler), så att appen får en enda sorts svar att förstå.
            : problemDetailsFactory.CreateValidationProblemDetails(
                context.HttpContext,
                context.ModelState,
                StatusCodes.Status400BadRequest,
                title: "Formuläret är inte komplett",
                detail: "Rätta fälten och försök igen.");

        // application/problem+json är innehållstypen för ProblemDetails, samma som de andra felsvaren har.
        return new BadRequestObjectResult(problem) { ContentTypes = { "application/problem+json" } };
    }
}
