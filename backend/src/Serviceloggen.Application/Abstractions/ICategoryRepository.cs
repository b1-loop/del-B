using Serviceloggen.Application.Categories;

namespace Serviceloggen.Application.Abstractions;

// Kontraktet för att läsa kategorier. Implementationen (CategoryRepository) ligger i Infrastructure.
// Det finns inga metoder för att lägga till eller ändra: kategorierna läggs in med seed-datan.
public interface ICategoryRepository
{
    // Hämtar alla kategorier i den ordning de ska visas i formuläret.
    Task<IReadOnlyList<CategoryItem>> GetAllAsync();

    // Sant om det finns en kategori med det id:t. Används när ett problem loggas,
    // så att ett påhittat kategori-id i anropet ger ett begripligt fel i stället för ett databasfel.
    Task<bool> ExistsAsync(int categoryId);
}
