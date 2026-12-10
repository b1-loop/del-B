namespace Serviceloggen.Application.Categories;

// En kategori så som formuläret "Logga problem" visar den i sin lista (US-1.1).
// En läsmodell, som OpenIssueItem: bara det vyn behöver, utan regler.
// Id skickas tillbaka till API:t när problemet sparas. Namnet är det användaren ser.
public record CategoryItem(int Id, string Name);
