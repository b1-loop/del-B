using Microsoft.Extensions.DependencyInjection;
using Serviceloggen.Application.Abstractions;

namespace Serviceloggen.IntegrationTests.Persistence;

// Testar CategoryRepository mot en riktig databas med seed-datan.
[Collection(ApiCollection.Name)]
public class CategoryRepositoryTests
{
    private readonly ApiFactory _factory;

    public CategoryRepositoryTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // US-1.1: formuläret får de kategorier som finns i seed-datan, med "Övrigt" sist.
    [Fact]
    public async Task GetAll_SeededDatabase_ReturnsCategoriesWithOvrigtLast()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var categories = scope.ServiceProvider.GetRequiredService<ICategoryRepository>();

        var list = await categories.GetAllAsync();

        var names = list.Select(category => category.Name).ToList();
        Assert.Equal(new[] { "Hytt", "Butik", "Skyltning", "Wifi", "Restaurang", "Toalett", "Övrigt" }, names);

        // Så: varje kategori har ett eget id som formuläret kan skicka tillbaka.
        Assert.All(list, category => Assert.True(category.Id > 0));
        Assert.Equal(list.Count, list.Select(category => category.Id).Distinct().Count());
    }

    // US-1.2, andra kriteriet: det finns ingen kategori som heter "Säkerhet", oavsett stora och små bokstäver.
    [Fact]
    public async Task GetAll_SeededDatabase_HasNoCategoryForSafety()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var categories = scope.ServiceProvider.GetRequiredService<ICategoryRepository>();

        var list = await categories.GetAllAsync();

        Assert.DoesNotContain(list, category => category.Name.Contains("säkerhet", StringComparison.OrdinalIgnoreCase));
    }

    // Ett kategori-id som finns ger sant, ett påhittat ger falskt.
    [Fact]
    public async Task Exists_KnownAndUnknownId_AnswersTrueAndFalse()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var categories = scope.ServiceProvider.GetRequiredService<ICategoryRepository>();
        var known = (await categories.GetAllAsync())[0].Id;

        Assert.True(await categories.ExistsAsync(known));
        Assert.False(await categories.ExistsAsync(999_999));
    }
}
