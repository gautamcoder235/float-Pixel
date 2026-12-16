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
    public static readonly SpringSpec CapsuleMorph = new(195.0, 27.9);
    public static readonly SpringSpec ExpandArrival = new(240.0, 29.5);
    public static readonly SpringSpec CollapseDeparture = new(260.0, 32.2);
    public static readonly SpringSpec CompactResize = new(235.0, 30.5);
    public static readonly SpringSpec HudMorph = new(290.0, 33.8);
    public static readonly SpringSpec HoverBreath = new(340.0, 28.0);
    public static readonly SpringSpec OpacityGlide = new(260.0, 32.0);
    public static readonly SpringSpec Fade = new(320.0, 35.5);
    public static readonly SpringSpec PanelSwitch = new(440.0, 40.0);
    public static readonly SpringSpec TabProgress = new(360.0, 35.0);
    public static readonly SpringSpec TabIndicator = new(410.0, 31.5);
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
