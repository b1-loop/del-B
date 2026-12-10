using System.Text.Json;
using FluentValidation;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Serviceloggen.Application.Exceptions;
using Serviceloggen.Domain.Exceptions;

namespace Serviceloggen.Api.ErrorHandling;

// Den centrala felhanteringen. Alla fel (undantag) som kastas medan ett anrop behandlas hamnar här,
// och görs om till ett svar i formatet ProblemDetails med rätt statuskod.
// Controllers behöver därför ingen egen try/catch, och alla felsvar ser likadana ut.
// IExceptionHandler är ASP.NET Cores kontrakt för sådana klasser. Den kopplas in i Program.cs.
public class ApiExceptionHandler : IExceptionHandler
{
    private readonly IProblemDetailsService _problemDetails;
    private readonly ILogger<ApiExceptionHandler> _logger;

    // IProblemDetailsService skriver svaret som JSON. ILogger skriver till serverns logg.
    // Båda finns inbyggda i ASP.NET Core och kommer in genom dependency injection.
    public ApiExceptionHandler(IProblemDetailsService problemDetails, ILogger<ApiExceptionHandler> logger)
    {
        _problemDetails = problemDetails;
        _logger = logger;
    }

    // Anropas av ASP.NET Core när ett undantag har kastats. Svaret "true" betyder "jag har tagit hand om det".
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        // Valideringsfel får ett eget svar, eftersom de har en lista av fel och inte bara en text.
        if (exception is ValidationException validationException)
        {
            return await WriteValidationProblemAsync(httpContext, validationException);
        }

        // Dubblettvarningen får också ett eget svar, eftersom den bär med sig det befintliga problemet.
        if (exception is DuplicateIssueException duplicateException)
        {
            return await WriteDuplicateProblemAsync(httpContext, duplicateException);
        }

        // Väljer statuskod, rubrik och text efter vilken sorts fel det är.
        // De tre första är fel som vi själva har kastat med en text som är skriven för användaren.
        var (status, title, detail) = exception switch
        {
            // Användaren är inloggad men får inte göra det här (US-5.2, MB-1, MB-3).
            ForbiddenException => (StatusCodes.Status403Forbidden, "Åtkomst nekad", exception.Message),

            // En verksamhetsregel bröts, t.ex. att stänga ett problem utan kommentar.
            DomainException => (StatusCodes.Status400BadRequest, "Det går inte att göra så", exception.Message),

            // Det som skulle ändras har ändrats av någon annan under tiden (US-1.6, fjärde kriteriet).
            // 409 Conflict säger till appen: hämta det senaste läget och låt användaren försöka igen.
            ConflictException => (StatusCodes.Status409Conflict, "Problemet har ändrats", exception.Message),

            // Allt annat är ett programfel. Användaren får en allmän text och aldrig felets egen,
            // eftersom den kan innehålla tabellnamn, sökvägar eller annat som hjälper en angripare.
            _ => (StatusCodes.Status500InternalServerError, "Något gick fel", "Ett oväntat fel inträffade. Försök igen om en stund.")
        };

        // Oväntade fel skrivs i serverns logg med alla detaljer, så att de går att felsöka.
        // De väntade felen loggas inte som fel: att någon nekas är att systemet fungerar.
        if (status == StatusCodes.Status500InternalServerError)
        {
            _logger.LogError(exception, "Oväntat fel i {Method} {Path}", httpContext.Request.Method, httpContext.Request.Path);
        }

        httpContext.Response.StatusCode = status;

        // Skriver svaret som ProblemDetails (application/problem+json).
        return await _problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = new ProblemDetails { Status = status, Title = title, Detail = detail }
        });
    }

    // Svarar 409 när samma problem redan är öppet på arbetsplatsen (US-1.3). Ingenting har sparats.
    // 409 Conflict betyder att anropet i sig var riktigt, men krockar med något som redan finns.
    // Svaret är ett vanligt ProblemDetails med ett extra fält, "existingIssue", där det befintliga problemet står.
    // Appen visar det och låter användaren välja "Kommentera befintligt" eller "Spara ändå".
    private async ValueTask<bool> WriteDuplicateProblemAsync(HttpContext httpContext, DuplicateIssueException exception)
    {
        httpContext.Response.StatusCode = StatusCodes.Status409Conflict;

        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status409Conflict,
            Title = "Problemet är redan loggat",
            Detail = exception.Message
        };

        // Extensions är ProblemDetails plats för egna fält. De skrivs ut bredvid status, title och detail.
        problem.Extensions["existingIssue"] = exception.ExistingIssue;

        return await _problemDetails.TryWriteAsync(new ProblemDetailsContext { HttpContext = httpContext, ProblemDetails = problem });
    }

    // Svarar 400 när det som skickades in inte gick igenom valideringen (US-1.1, andra kriteriet).
    // Svaret är ett ValidationProblemDetails: ett vanligt ProblemDetails med ett extra fält, "errors",
    // där varje fält i formuläret har sin lista av felmeddelanden. Då kan appen visa felet vid rätt fält.
    private async ValueTask<bool> WriteValidationProblemAsync(HttpContext httpContext, ValidationException exception)
    {
        // Grupperar felen per fält: { "location": ["Plats måste anges."], "description": [...] }.
        // Fältnamnen görs om till liten begynnelsebokstav ("Location" blir "location"),
        // så att de stavas som i den JSON som appen skickade.
        var errors = exception.Errors
            .GroupBy(failure => JsonNamingPolicy.CamelCase.ConvertName(failure.PropertyName))
            .ToDictionary(group => group.Key, group => group.Select(failure => failure.ErrorMessage).ToArray());

        httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;

        return await _problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = new ValidationProblemDetails(errors)
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Formuläret är inte komplett",
                Detail = "Rätta fälten och försök igen."
            }
        });
    }
}
