namespace FloatPixel.Core.Interaction;

/// <summary>
/// Pure-geometry bounding box representing an interactive or passive UI target in DIP coordinates.
/// </summary>
public readonly record struct TargetHitBox(
    string Id,
    double Left,
    double Top,
    double Width,
    double Height,
    bool IsInteractive = true,
    int ZOrder = 0)
{
    public double Right => Left + Math.Max(0.0, Width);
    public double Bottom => Top + Math.Max(0.0, Height);
    public double CenterX => Left + Math.Max(0.0, Width) * 0.5;
    public double CenterY => Top + Math.Max(0.0, Height) * 0.5;
}

/// <summary>
/// Resolution outcome returned by <see cref="TargetHitArbitrator"/>.
/// </summary>
public readonly record struct HitCandidateDecision(
    string? TargetId,
    bool ExactHit,
    double DistanceDip);

/// <summary>
/// Pure mathematical target arbitration for dense desktop UI regions (DIP-independent, zero WPF dependencies).
/// Priority: exact highest-Z interactive hit -> expanded safe region -> strictly unambiguous proximity -> null fallback.
/// </summary>
public static class TargetHitArbitrator
{
    /// <summary>
    /// Returns true if (<paramref name="x"/>, <paramref name="y"/>) lies within <paramref name="box"/>.
    /// </summary>
    public static bool Contains(in TargetHitBox box, double x, double y) =>
        box.Width > 0 &&
        box.Height > 0 &&
        x >= box.Left &&
        x <= box.Right &&
        y >= box.Top &&
        y <= box.Bottom;

    /// <summary>
    /// Euclidean distance in DIPs from (<paramref name="x"/>, <paramref name="y"/>) to the nearest point inside <paramref name="box"/>.
    /// Returns 0 when inside the box.
    /// </summary>
    public static double DistanceToBounds(in TargetHitBox box, double x, double y)
    {
        if (box.Width <= 0 || box.Height <= 0) return double.PositiveInfinity;
        double dx = x < box.Left ? box.Left - x : (x > box.Right ? x - box.Right : 0.0);
        double dy = y < box.Top ? box.Top - y : (y > box.Bottom ? y - box.Bottom : 0.0);
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>
    /// Expands a visual target's hit bounds symmetrically or per-edge while clamping strictly inside
    /// a painted safe container (e.g., so AllowsTransparency layered click-through boundaries are never crossed).
    /// </summary>
    public static TargetHitBox ExpandClampedHitBounds(
        in TargetHitBox visualBox,
        double padLeft,
        double padTop,
        double padRight,
        double padBottom,
        in TargetHitBox paintedContainerClamp)
    {
        double left = Math.Max(paintedContainerClamp.Left, visualBox.Left - Math.Max(0.0, padLeft));
        double top = Math.Max(paintedContainerClamp.Top, visualBox.Top - Math.Max(0.0, padTop));
        double right = Math.Min(paintedContainerClamp.Right, visualBox.Right + Math.Max(0.0, padRight));
        double bottom = Math.Min(paintedContainerClamp.Bottom, visualBox.Bottom + Math.Max(0.0, padBottom));
        return new TargetHitBox(
            visualBox.Id,
            left,
            top,
            Math.Max(0.0, right - left),
            Math.Max(0.0, bottom - top),
            visualBox.IsInteractive,
            visualBox.ZOrder);
    }

    /// <summary>
    /// Resolves which candidate owns (<paramref name="x"/>, <paramref name="y"/>) deterministically:
    /// 1. Exact hit on an interactive target with the highest ZOrder (ties broken by smaller area / child priority).
    /// 2. Expanded hit tolerance when strictly within <paramref name="maxToleranceDip"/> AND strictly better
    ///    than the runner-up by <paramref name="ambiguityMarginDip"/>; otherwise returns null so native WPF handles it.
    /// </summary>
    public static HitCandidateDecision ResolveBestTarget(
        double x,
        double y,
        IReadOnlyList<TargetHitBox>? candidates,
        double maxToleranceDip = 0.0,
        double ambiguityMarginDip = 1.5)
    {
        if (candidates is null || candidates.Count == 0)
        {
            return new HitCandidateDecision(null, ExactHit: false, double.PositiveInfinity);
        }

        TargetHitBox? exactBest = null;
        double exactBestArea = double.PositiveInfinity;

        for (int i = 0; i < candidates.Count; i++)
        {
            var c = candidates[i];
            if (!c.IsInteractive || !Contains(in c, x, y)) continue;

            double area = c.Width * c.Height;
            if (exactBest is null ||
                c.ZOrder > exactBest.Value.ZOrder ||
                (c.ZOrder == exactBest.Value.ZOrder && area < exactBestArea))
            {
                exactBest = c;
                exactBestArea = area;
            }
        }

        if (exactBest is { } match)
        {
            return new HitCandidateDecision(match.Id, ExactHit: true, 0.0);
        }

        if (maxToleranceDip <= 0.0)
        {
            return new HitCandidateDecision(null, ExactHit: false, double.PositiveInfinity);
        }

        string? nearestId = null;
        double bestDist = double.PositiveInfinity;
        double secondBestDist = double.PositiveInfinity;

        for (int i = 0; i < candidates.Count; i++)
        {
            var c = candidates[i];
            if (!c.IsInteractive || c.Width <= 0 || c.Height <= 0) continue;

            double d = DistanceToBounds(in c, x, y);
            if (d > maxToleranceDip) continue;

            if (d < bestDist)
            {
                secondBestDist = bestDist;
                bestDist = d;
                nearestId = c.Id;
            }
            else if (d < secondBestDist)
            {
                secondBestDist = d;
            }
        }

        if (nearestId is null)
        {
            return new HitCandidateDecision(null, ExactHit: false, double.PositiveInfinity);
        }

        // Ambiguity guard: only steal a near-miss if clearly separated from any competing neighbor.
        if (!double.IsPositiveInfinity(secondBestDist) && (secondBestDist - bestDist) < ambiguityMarginDip)
        {
            return new HitCandidateDecision(null, ExactHit: false, bestDist);
        }

        return new HitCandidateDecision(nearestId, ExactHit: false, bestDist);
    }
}
