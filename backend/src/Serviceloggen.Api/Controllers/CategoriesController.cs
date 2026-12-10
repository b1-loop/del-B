using Microsoft.AspNetCore.Mvc;
using Serviceloggen.Application.Abstractions;

namespace Serviceloggen.Api.Controllers;

// Lämnar ut kategorierna till formuläret "Logga problem" (US-1.1).
// Här finns ingen tjänst mellan controllern och kontraktet, till skillnad från de andra controllrarna.
// En tjänst behövs när det finns en regel att kontrollera. Kategorierna får läsas av alla som är inloggade,
// och den kontrollen görs redan av FallbackPolicy i Program.cs, eftersom klassen saknar [AllowAnonymous].
// Det finns bara GET: kategorier läggs in med seed-datan och kan inte skapas eller ändras genom API:t (KF-9).
[ApiController]
[Route("api/categories")]
public class CategoriesController : ControllerBase
{
    private readonly ICategoryRepository _categories;

    public CategoriesController(ICategoryRepository categories)
    {
        _categories = categories;
    }

    // GET /api/categories
    // Svarar 200 med alla kategorier, i den ordning formuläret ska visa dem. Svarar 401 utan giltig token.
    // Listan innehåller aldrig någon kategori för säkerhet (US-1.2).
    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        return Ok(await _categories.GetAllAsync());
    }
}
