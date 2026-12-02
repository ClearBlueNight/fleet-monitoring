namespace Fleet.Domain;

public static class StatusRules
{
    public const double MovingTresholdKmh = 3.0;

    public static TruckStatus Determine(bool engingOn, double speedKmh) =>
        !engingOn ? TruckStatus.Stopped
        : speedKmh >= MovingTresholdKmh ? TruckStatus.Moving
        : TruckStatus.Idle;
}