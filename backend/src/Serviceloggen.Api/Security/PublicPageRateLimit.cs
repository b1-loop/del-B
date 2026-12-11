using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace Serviceloggen.Api.Security;

// Ett tak för hur många anrop en och samma avsändare får göra per minut mot den publika passagerarsidan.
// Sidan kräver ingen inloggning (KF-8), så vem som helst kan anropa den. Koden i adressen har ungefär
// 850 miljarder möjliga värden och går inte att gissa sig till, men taket är ett extra lager (MB-4, beslut 74):
// det bromsar den som ändå provar koder på löpande band, och den som bara öser anrop mot sidan.
// Taket bygger på samma inbyggda begränsare som inloggningstaket, och räknar avsändare på samma sätt.
public static class PublicPageRateLimit
{
    // Namnet på regeln. PublicController pekar ut den med [EnableRateLimiting(PublicPageRateLimit.PolicyName)].
    public const string PolicyName = "public";

    // Används om inställningen PublicRateLimit:RequestsPerMinute saknas.
    // 60 i minuten är ett anrop i sekunden: gott om utrymme för en passagerare som laddar om sidan,
    // och för flera passagerare som delar adress genom fartygets nät.
    private const int DefaultRequestsPerMinute = 60;

    // Lägger till regeln. Anropas från Program.cs, direkt efter LoginRateLimit.Configure,
    // som också bestämmer hur svaret ser ut när ett tak är nått.
    public static void AddPolicy(RateLimiterOptions options, IConfiguration configuration)
    {
        var requestsPerMinute = configuration.GetValue("PublicRateLimit:RequestsPerMinute", DefaultRequestsPerMinute);

        // Samma uppbyggnad som inloggningstaket: ett fack per avsändare, en räknare som nollställs varje minut,
        // och anrop över taket nekas direkt.
        options.AddPolicy(PolicyName, httpContext => RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: LoginRateLimit.SenderOf(httpContext),
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = requestsPerMinute,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    }
}
