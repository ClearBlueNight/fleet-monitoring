using Fleet.Simulator.Geo;
using Fleet.Simulator.Routes;

namespace Fleet.UnitTests;

public class RouteTests
{
    // Starts at (0, 0), goes east to (0, 1), then north to (1, 1): two legs of about 111 km each.
    private static Route LShape() => new("test", new[] { (0.0, 0.0), (0.0, 1.0), (1.0, 1.0) });

    [Fact]
    public void Berlin_to_Warsaw_is_about_517_km_in_a_straight_line()
    {
        var km = GeoMath.DistanceKm(52.5200, 13.4050, 52.2297, 21.0122);
        Assert.InRange(km, 512, 522);
    }

    [Fact]
    public void Distance_between_identical_points_is_zero()
    {
        Assert.Equal(0, GeoMath.DistanceKm(48.2, 16.4, 48.2, 16.4), precision: 9);
    }

    [Theory]
    [InlineData(0.0, 1.0, 90)]      // east
    [InlineData(1.0, 0.0, 0)]       // north
    [InlineData(0.0, -1.0, 270)]    // west
    [InlineData(-1.0, 0.0, 180)]    // south
    public void Bearing_points_in_the_right_compass_direction(double dLat, double dLon, int expected)
    {
        Assert.Equal(expected, GeoMath.BearingDegrees(0, 0, dLat, dLon));
    }

    [Fact]
    public void Length_is_the_sum_of_both_legs()
    {
        Assert.InRange(LShape().LengthKm, 222, 223);      // 2 x 111.2 km
    }

    [Fact]
    public void Start_and_end_of_the_route()
    {
        var route = LShape();

        var start = route.PositionAt(0);
        var end = route.PositionAt(route.LengthKm);

        Assert.Equal(0, start.Lat, precision: 6);
        Assert.Equal(0, start.Lon, precision: 6);
        Assert.Equal(1, end.Lat, precision: 6);
        Assert.Equal(1, end.Lon, precision: 6);
    }

    [Fact]
    public void Halfway_is_the_corner()
    {
        var route = LShape();

        var middle = route.PositionAt(route.LengthKm / 2);

        Assert.Equal(0, middle.Lat, precision: 3);
        Assert.Equal(1, middle.Lon, precision: 3);
    }

    [Fact]
    public void Heading_follows_the_leg_the_truck_is_on()
    {
        var route = LShape();

        Assert.Equal(90, route.PositionAt(route.LengthKm * 0.25).Heading);   // first leg: east
        Assert.Equal(0, route.PositionAt(route.LengthKm * 0.75).Heading);    // second leg: north
    }

    [Fact]
    public void Reverse_drives_the_same_road_backwards()
    {
        var route = LShape();

        var start = route.PositionAt(0, reverse: true);
        var onSecondLegBackwards = route.PositionAt(route.LengthKm * 0.25, reverse: true);

        Assert.Equal(1, start.Lat, precision: 6);                       // reverse starts at the far end
        Assert.Equal(1, start.Lon, precision: 6);
        Assert.Equal(180, onSecondLegBackwards.Heading);                // the north leg, driven south
    }

    [Fact]
    public void Distance_beyond_the_route_is_clamped_to_its_ends()
    {
        var route = LShape();

        var past = route.PositionAt(route.LengthKm + 500);
        var before = route.PositionAt(-5);

        Assert.Equal(1, past.Lat, precision: 6);
        Assert.Equal(0, before.Lat, precision: 6);
    }

    [Fact]
    public void A_route_needs_at_least_two_points()
    {
        Assert.Throws<ArgumentException>(() => new Route("bad", new[] { (0.0, 0.0) }));
    }

    [Theory]
    [InlineData("rotterdam-milano", 900, 1150)]
    [InlineData("berlin-warsaw", 500, 650)]
    [InlineData("madrid-lyon", 1000, 1300)]
    [InlineData("vienna-budapest", 200, 300)]
    public void Real_routes_load_with_a_plausible_length(string name, double minKm, double maxKm)
    {
        var path = FindRouteFile(name);

        var route = OsrmRouteLoader.Load(path);

        Assert.InRange(route.LengthKm, minKm, maxKm);
        var start = route.PositionAt(0);
        var end = route.PositionAt(route.LengthKm);
        Assert.NotEqual((start.Lat, start.Lon), (end.Lat, end.Lon));
    }

    private static string FindRouteFile(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "data", "routes", name + ".json");
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        throw new FileNotFoundException($"data/routes/{name}.json not found above {AppContext.BaseDirectory}");
    }

    [Fact]
    public void A_bearing_just_west_of_north_rounds_to_0_and_never_to_360()
    {
        // The true bearing is about 359.94 degrees, which rounds up to 360.
        Assert.Equal(0, GeoMath.BearingDegrees(0, 0, 1, -0.001));
    }

    [Theory]
    [InlineData("rotterdam-milano")]
    [InlineData("berlin-warsaw")]
    [InlineData("madrid-lyon")]
    [InlineData("vienna-budapest")]
    public void Every_heading_along_a_real_route_is_a_valid_compass_value(string name)
    {
        var route = OsrmRouteLoader.Load(FindRouteFile(name));

        for (var km = 0.0; km <= route.LengthKm; km += 0.01)        // a probe every 10 metres
        {
            Assert.InRange(route.PositionAt(km).Heading, 0, 359);
            Assert.InRange(route.PositionAt(km, reverse: true).Heading, 0, 359);
        }
    }
}