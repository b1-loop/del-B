using Serviceloggen.Domain.Enums;
using Serviceloggen.Domain.Entities;

namespace Serviceloggen.UnitTests.Domain;

// Enhetstester för regeln som avgör om två texter är samma plats (KF-6).
// Regeln används för att märka ett problem som återkommande när samma plats har loggats tidigare.
public class IssueNormalizeLocationTests
{
    // Olika sätt att skriva samma plats ger samma standardform: stora och små bokstäver,
    // mellanslag i kanterna, flera mellanslag i rad och tabbar spelar ingen roll.
    [Theory]
    [InlineData("Hytt 7312")]
    [InlineData("hytt 7312")]
    [InlineData("HYTT 7312")]
    [InlineData("  Hytt 7312  ")]
    [InlineData("hytt  7312")]
    [InlineData("Hytt\t7312")]
    [InlineData(" hYTT \t  7312 ")]
    public void NormalizeLocation_SamePlaceWrittenDifferently_GivesSameResult(string written)
    {
        Assert.Equal("hytt 7312", Issue.NormalizeLocation(written));
    }

    // Å, Ä och Ö görs om till små bokstäver som alla andra.
    [Fact]
    public void NormalizeLocation_SwedishLetters_AreLowercased()
    {
        Assert.Equal("café däck 8 över åket", Issue.NormalizeLocation("CAFÉ  DÄCK 8 ÖVER ÅKET"));
    }

    // Olika platser förblir olika. Regeln ska inte slå ihop sådant som faktiskt skiljer sig:
    // ett annat nummer, eller samma tecken utan mellanslag emellan.
    [Theory]
    [InlineData("Hytt 7312", "Hytt 7313")]
    [InlineData("Hytt 7312", "Hytt7312")]
    [InlineData("Butik däck 7", "Butik däck 8")]
    [InlineData("Hytt 7312", "Hytt 7312 badrum")]
    public void NormalizeLocation_DifferentPlaces_StayDifferent(string first, string second)
    {
        Assert.NotEqual(Issue.NormalizeLocation(first), Issue.NormalizeLocation(second));
    }

    // Det som sparas på problemet är platsen så som den skrevs (utan mellanslag i kanterna),
    // inte standardformen. Den används bara vid jämförelse.
    [Fact]
    public void IsAtSameLocationAs_ComparesNormalizedButKeepsOriginalText()
    {
        var issue = new Issue(workplaceId: 1, departureId: null, categoryId: 1, createdById: 1,
            "Hytt 7312", "Låset kärvar.", severity: IssueSeverity.Medium, new DateTime(2026, 12, 10, 8, 0, 0, DateTimeKind.Utc));

        Assert.True(issue.IsAtSameLocationAs("hytt  7312"));
        Assert.True(issue.IsAtSameLocationAs(" HYTT 7312 "));
        Assert.False(issue.IsAtSameLocationAs("Hytt 7313"));
        Assert.Equal("Hytt 7312", issue.Location);
    }
}
