using System.Text.Json;

namespace Fleet.Simulator.Routes;

public static class OsrmRouteLoader
{
    public static Route Load(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;
    
        var code = root.GetProperty("code").ToString();
        if(code != "Ok")
            throw new InvalidDataException($"{path}: OSRM answered '{code}'.");
    
        var coordinates = root.GetProperty("routes")[0].GetProperty("geometry").GetProperty("coordinates");

        var points = new List<(double Lat, double Lon)>();
        foreach ( var c in coordinates.EnumerateArray())
        {
            var lon = c[0].GetDouble();
            var lat = c[1].GetDouble();

            if(points.Count > 0 && points[^1].Lat == lat && points[^1].Lon == lon)
                continue; // Skips repeated points
            points.Add((lat, lon));
        }

        return new Route(Path.GetFileNameWithoutExtension(path), points);
    }
}