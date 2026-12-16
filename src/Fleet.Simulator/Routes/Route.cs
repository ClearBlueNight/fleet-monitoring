using System.Drawing;
using Fleet.Simulator.Geo;

namespace Fleet.Simulator.Routes;

public readonly record struct RoutePoint (double Lat, double Lon, int Heading);

public sealed class Route
{
    private readonly double[] _lat; 
    private readonly double[] _lon;
    private readonly double[] _cumulativeKm; // distance from each point

    public string Name { get; }
    public double LengthKm => _cumulativeKm[^1];

    public Route(string name, IReadOnlyList<(double Lat, double Lon)> points)
    {
        if(points.Count < 2)
            throw new ArgumentException("A route needs at least two points.", nameof(points));

        Name = name;
        _lat = points.Select(p => p.Lat).ToArray();
        _lon = points.Select(p => p.Lon).ToArray();
        _cumulativeKm = new double[points.Count];

        for (var i = 1; i < points.Count; i++)
        {
           _cumulativeKm[i] = _cumulativeKm[i - 1] + 
                    GeoMath.DistanceKm(_lat[i - 1], _lon[i - 1], _lat[i], _lon[i]);
        }
    }

    public RoutePoint PositionAt(double distanceKm, bool reverse = false)
    {
        var driven = Math.Clamp(distanceKm, 0, LengthKm);
        var along = reverse ? LengthKm - driven : driven; // distance from the routes start

        // Find the segment [i, i+1] that contains "along"
        var i = Array.BinarySearch(_cumulativeKm, along);
        if(i < 0) i = ~i - 1; 
        i = Math.Clamp(i, 0, _cumulativeKm.Length - 2);

        var segmentKm = _cumulativeKm[i + 1] - _cumulativeKm[i];
        var fraction = segmentKm <= 0 ? 0 : (along - _cumulativeKm[i]) / segmentKm;

        var lat = _lat[i] + (_lat[i + 1] - _lat[i]) * fraction;
        var lon = _lon[i] + (_lon[i + 1] - _lon[i]) * fraction;
    
        var heading = reverse 
            ? GeoMath.BearingDegrees(_lat[i + 1], _lon[i + 1], _lat[i], _lon[i])
            : GeoMath.BearingDegrees(_lat[i], _lon[i], _lat[i + 1], _lon[i + 1]);

        return new RoutePoint(lat, lon, heading);
    }
}