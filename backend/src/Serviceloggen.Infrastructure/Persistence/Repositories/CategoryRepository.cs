using Microsoft.EntityFrameworkCore;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Categories;

namespace Serviceloggen.Infrastructure.Persistence.Repositories;

// Läser kategorier ur databasen med EF Core. Uppfyller kontraktet ICategoryRepository från Application.
public class CategoryRepository : ICategoryRepository
{
    private readonly AppDbContext _db;

    public CategoryRepository(AppDbContext db)
    {
        _db = db;
    }

    // Hämtar alla kategorier som färdiga rader till formulärets lista.
    public async Task<IReadOnlyList<CategoryItem>> GetAllAsync()
    {
        return await _db.Categories
            // Ordningen är den som kategorierna lades in i, med "Övrigt" sist.
            // Sortering på namnet hade berott på databasens språkinställning: med engelska regler
            // hamnar "Övrigt" bland O i stället för sist, som i det svenska alfabetet.
            .OrderBy(category => category.Id)
            .Select(category => new CategoryItem(category.Id, category.Name))
            .ToListAsync();
    }

    // AnyAsync frågar bara "finns det någon rad?" och hämtar ingen data.
    public async Task<bool> ExistsAsync(int categoryId)
    {
        return await _db.Categories.AnyAsync(category => category.Id == categoryId);
    }
}
