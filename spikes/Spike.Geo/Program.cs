using System.Diagnostics;
using System.Text.Json;
using NetTopologySuite;
using NetTopologySuite.Features;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.Index.Strtree;
using NetTopologySuite.IO.Converters;
using NetTopologySuite.LinearReferencing;


// Loading country polygons
var path = args.FirstOrDefault() ?? "../../data/geo/ne_110m_admin_0_countries.geojson";
var json = await File.ReadAllTextAsync(path);

var jsonOptions = new JsonSerializerOptions();
jsonOptions.Converters.Add(new GeoJsonConverterFactory());
var countries = JsonSerializer.Deserialize<FeatureCollection>(json, jsonOptions);

Console.WriteLine($"Loaded {countries!.Count} features");
Console.WriteLine($"Attributes of the first feature: " + 
                  string.Join(", ", countries[0].Attributes.GetNames()));

// Country name attribute
string CountryName(IFeature feature)
{
    foreach(var key in new[] { "NAME", "name", "ADMIN", "admin"})
        if(feature.Attributes.Exists(key))
            return feature.Attributes[key]?.ToString() ?? "";

    return "?";
}

// Spatial index
var index = new STRtree<(string Name, IPreparedGeometry Shape)>();
foreach (var feature in countries)
    index.Insert(feature.Geometry.EnvelopeInternal,
        (CountryName(feature), PreparedGeometryFactory.Prepare(feature.Geometry)));
index.Build();

// which country contains this position
var factory = NtsGeometryServices.Instance.CreateGeometryFactory(4326); // WGS84

string? CountryAt(double lat, double lon)
{
    var point = factory.CreatePoint(new Coordinate(lon, lat));
    foreach( var candidate in index.Query(point.EnvelopeInternal))
        if (candidate.Shape.Covers(point))
            return candidate.Name;

    return null; // sea/nodata
}

var cities = new (string City, double Lat, double Lon, string Expected)[]
{
    ("Berlin",     52.5200, 13.4050, "Germany"),
    ("Prague",     50.0755, 14.4378, "Czech"),
    ("Warsaw",     52.2297, 21.0122, "Poland"),
    ("Vienna",     48.2082, 16.3738, "Austria"),
    ("Budapest",   47.4979, 19.0402, "Hungary"),
    ("Paris",      48.8566,  2.3522, "France"),
    ("Madrid",     40.4168, -3.7038, "Spain"),
    ("Rome",       41.9028, 12.4964, "Italy"),
    ("Amsterdam",  52.3676,  4.9041, "Netherlands"),
    ("Belgrade",   44.7866, 20.4489, "Serbia"),
};

var failures = 0;
foreach (var c in cities)
{
    var found = CountryAt(c.Lat, c.Lon);
    var ok = found is not null && found.StartsWith(c.Expected, StringComparison.OrdinalIgnoreCase);
    if(!ok) failures++;
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {c.City,-10} -> {found ?? "(none)"}");
}

void Check(string name, bool ok, string detail = "")
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name} {detail}");
    if(!ok) failures++;
}

// Following a route(for simulator)
var route = factory.CreateLineString(new[]
{
    new Coordinate(13.4050, 52.5200),     // Berlin  (lon, lat)
    new Coordinate(21.0122, 52.2297),     // Warsaw
});

var along = new LengthIndexedLine(route);

const int steps = 200;
var positions = new List<Coordinate>();
for (var i = 0; i <= steps; i++)
{
    positions.Add(along.ExtractPoint(route.Length * i / steps));
}

var sequence = positions.Select(p => CountryAt(p.Y, p.X)).ToList();

// Border crossing - country change between samlpes
// 'confirmations' = how many consecutive samples must be in the new country.
List<(int Index, string From, string To)> DetectCrossings(IReadOnlyList<string?> seq, int confirmations)
{
    var events = new List<(int Index, string From, string To)>();
    string? current = null;        // confirmed country
    string? candidate = null;      // country we might be entering
    var candidateStart = 0;
    var streak = 0;

    for (var i = 0; i < seq.Count; i++)
    {
        var country = seq[i];
        if (country is null) continue; // sea/nodata ignored
        if (current is null) { current = country; continue; }
        if (country == current) { candidate = null; streak = 0; continue; }

        if (country == candidate) streak++;
        else { candidate = country; candidateStart = i; streak = 1;}

        if (streak >= confirmations)
        {
            events.Add((candidateStart, current, country)!); // time of first sample
            current = country;
            candidate = null;
            streak = 0;
        }
    }
    return events;
}

var crossings = DetectCrossings(sequence, 1);
foreach (var x in crossings)
    Console.WriteLine($"crossing at sample {x.Index}: {x.From} -> {x.To} " +
                      $"(lon {positions[x.Index].X:F3}, lat {positions[x.Index].Y:F3})");

Check("Berlin -> Warsaw has exactly one crossing, Germany -> Poland",
      crossings.Count == 1 && crossings[0].From == "Germany" && crossings[0].To == "Poland");

// GPS noise exactly at the border, presek puta i granice
var idx = crossings[0].Index;
Coordinate a = positions[idx - 1], b = positions[idx];
var countryA = CountryAt(a.Y, a.X);

double lo = 0;
double hi = 1;
for ( var k = 0; k < 40; k++)
{
    var mid = (lo + hi) / 2;
    var p = new Coordinate(a.X + (b.X - a.X) * mid, a.Y + (b.Y - a.Y) * mid);
    if (CountryAt(p.Y, p.X) == countryA) lo = mid;
    else hi = mid;
}

var borderT = (lo + hi) / 2;
Console.WriteLine($"border on the route: lon {a.X + (b.X - a.X) * borderT:F4}");

var noisy = new List<string?>();
for (var k = 0; k < 3; k++) noisy.Add(countryA);                         // clearly in Germany
for (var k = 0; k < 10; k++)                                             // jitter around the border
{
    var t = borderT + (k % 2 == 0 ? -0.01 : 0.01);                        // about 1% of one step (tens of metres)
    noisy.Add(CountryAt(a.Y + (b.Y - a.Y) * t, a.X + (b.X - a.X) * t));
}
for (var k = 0; k < 5; k++) noisy.Add(CountryAt(b.Y, b.X + 0.05));       // clearly in Poland

var naive     = DetectCrossings(noisy, 1).Count;
var debounced = DetectCrossings(noisy, 3).Count;
Console.WriteLine($"noisy border: naive detection = {naive} events, with 3 confirmations = {debounced} event(s)");
Check("debouncing turns the noisy border into exactly one crossing", naive > 1 && debounced == 1);

// Speed, 100k x
var rng = new Random(42);
const int lookups = 100_000;
var hits = 0;
var sw = Stopwatch.StartNew();
for (var i = 0; i < lookups; i++)
{
    var lat = 36 + rng.NextDouble() * 24;       // 36 to 60 N
    var lon = -10 + rng.NextDouble() * 40;      // 10 W to 30 E
    if (CountryAt(lat, lon) is not null) hits++;
}
sw.Stop();
var microseconds = sw.Elapsed.TotalMilliseconds * 1000 / lookups;
Console.WriteLine($"{lookups:N0} lookups in {sw.ElapsedMilliseconds} ms = {microseconds:F1} µs each ({hits:N0} on land)");
Check("under 1 ms per lookup", microseconds < 1000);

Console.WriteLine(failures == 0 ? "\nALL PASSED" : $"\nFAILED: {failures}");
return failures == 0 ? 0 : 1; 