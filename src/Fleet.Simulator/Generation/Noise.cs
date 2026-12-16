namespace Fleet.Simulator.Generation;

public static class Noise
{
    private static ulong Mix(ulong z)
    {
        z += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    public static double Unit(ulong seed, long tick, int channel)
    {
        var hash = Mix(seed ^ Mix((ulong)tick) ^ Mix(0xD1B54A32D192ED03UL * (ulong)(channel + 1)));
        return (hash >> 11) * (1.0 / (1UL << 53));
    }
}