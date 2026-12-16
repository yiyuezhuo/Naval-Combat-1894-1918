using System.Text.Json;
using System.Xml.Linq;

namespace NavalCombat.Tests;

public sealed class ScenarioCatalogTests
{
    [Fact]
    public void AllListedScenariosResolveShipsClassesAndLeaders()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "TestData");
        XElement Load(string file) => XElement.Load(Path.Combine(directory, file));
        HashSet<string> Ids(XElement catalog)
        {
            var ids = new HashSet<string>();
            foreach (var entry in catalog.Elements())
            {
                var id = (string)entry.Element("objectId");
                Assert.False(string.IsNullOrWhiteSpace(id));
                Assert.True(ids.Add(id), $"Duplicate {entry.Name} ID {id}");
            }
            return ids;
        }

        void CheckReferences(XElement source, string field, HashSet<string> ids, string file)
        {
            foreach (var reference in source.Descendants(field).Where(e => !string.IsNullOrWhiteSpace(e.Value)))
                Assert.True(ids.Contains(reference.Value), $"{file} has an unresolved {field} {reference.Value}");
        }

        var classes = Ids(Load("ShipClasses.xml"));
        var leaders = Ids(Load("Leaders.xml"));
        var namedShips = Load("NamedShips.xml");
        var ships = Ids(namedShips);
        CheckReferences(namedShips, "shipClassObjectId", classes, "NamedShips.xml");
        CheckReferences(namedShips, "referenceObjectId", leaders, "NamedShips.xml");
        CheckReferences(namedShips, "leaderObjectId", leaders, "NamedShips.xml");

        using var catalog = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "ScenarioCatalog.json")));
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in catalog.RootElement.GetProperty("entries").EnumerateArray())
        {
            var file = entry.GetProperty("file").GetString();
            Assert.True(files.Add(file), $"Duplicate scenario {file}");
            var scenario = Load(file);
            CheckReferences(scenario, "namedShipObjectId", ships, file);
            CheckReferences(scenario, "leaderObjectId", leaders, file);
            CheckReferences(scenario, "referenceObjectId", leaders, file);
        }
        Assert.NotEmpty(files);
    }
}
