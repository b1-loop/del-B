namespace Serviceloggen.IntegrationTests;

// Gör att alla testklasser som är märkta med [Collection(ApiCollection.Name)] delar på en enda ApiFactory,
// alltså ett API och en databas. Utan den hade varje testklass startat en egen container.
// Tester i samma samling körs dessutom ett i taget, så att de inte stör varandra i den delade databasen.
// Klassen är tom med flit. xUnit läser bara attributet och gränssnittet.
[CollectionDefinition(Name)]
public class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "Api";
}
