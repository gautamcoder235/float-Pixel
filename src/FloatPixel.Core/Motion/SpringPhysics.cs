namespace FloatPixel.Core.Motion;

/// <summary>
/// Parameters for a critically damped or lightly underdamped second-order spring.
/// </summary>
public readonly record struct SpringSpec(double Stiffness, double Damping)
{
    public static SpringSpec Scaled(SpringSpec baseline, string? motion, string? speed)
    {
        double stiffnessScale = speed?.ToLowerInvariant() switch
        {
            "fast" => 1.38,
            "slow" => 0.72,
            _ => 1.0
        };

        double dampingRatioAdjust = motion?.ToLowerInvariant() switch
        {
            "calm" => 1.18,       // higher damping, zero overshoot
            "expressive" => 0.84, // slight tactile bounce
            _ => 1.0              // balanced
        };

        double k = baseline.Stiffness * stiffnessScale;
        double c = baseline.Damping * Math.Sqrt(stiffnessScale) * dampingRatioAdjust;
        return new SpringSpec(k, c);
    }
}

/// <summary>
/// Asymmetric motion presets inspired by OpenPixel 240Hz spring physics and
/// notchX motion choreography ("Arrival springs, departure does not").
/// </summary>
public static class SpringPresets
{
    public static readonly SpringSpec ExpandArrival = new(275.0, 27.8);
    public static readonly SpringSpec CollapseDeparture = new(370.0, 38.5);
    public static readonly SpringSpec CompactResize = new(245.0, 30.0);
    public static readonly SpringSpec HudMorph = new(330.0, 32.5);
    public static readonly SpringSpec HoverBreath = new(380.0, 26.5);
    public static readonly SpringSpec OpacityGlide = new(280.0, 33.5);
    public static readonly SpringSpec Fade = new(340.0, 36.8);
    public static readonly SpringSpec PanelSwitch = new(520.0, 42.0);
    public static readonly SpringSpec TabProgress = new(390.0, 34.5);
    public static readonly SpringSpec TabIndicator = new(440.0, 30.5);
}

/// <summary>
/// Frame-rate-independent 1D spring integrator using fixed 240 Hz substepping.
/// </summary>
public sealed class SpringChannel
{
    private const double SubstepSeconds = 1.0 / 240.0;

    public double Value { get; private set; }
    public double Velocity { get; private set; }
    public double Target { get; set; }

    public SpringChannel(double initialValue = 0)
    {
        Value = initialValue;
        Target = initialValue;
    }

    public void Snap(double value)
    {
        Value = value;
        Target = value;
        Velocity = 0;
    }

    public void Impulse(double deltaVelocity)
    {
        Velocity += deltaVelocity;
    }

    public bool IsSettled(double positionTolerance = 0.12, double velocityTolerance = 0.25) =>
        Math.Abs(Target - Value) <= positionTolerance && Math.Abs(Velocity) <= velocityTolerance;

    public double Step(double dtSeconds, SpringSpec spec, double positionTolerance = 0.12, double velocityTolerance = 0.25)
    {
        double clampedDt = Math.Clamp(dtSeconds, 0.0, 0.05);
        int steps = Math.Max(1, (int)Math.Ceiling(clampedDt / SubstepSeconds));
        double h = clampedDt / steps;

        for (int i = 0; i < steps; i++)
        {
            double force = (Target - Value) * spec.Stiffness;
            double dampingForce = Velocity * spec.Damping;
            double accel = force - dampingForce;
            Velocity += accel * h;
            Value += Velocity * h;
        }

        if (IsSettled(positionTolerance, velocityTolerance))
        {
            Value = Target;
            Velocity = 0;
        }

        return Value;
    }
}
