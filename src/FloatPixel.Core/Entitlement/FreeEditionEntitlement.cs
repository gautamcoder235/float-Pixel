namespace FloatPixel.Core.Entitlement;

/// <summary>
/// Permanent Free Edition product model.
/// All features are unconditionally enabled with zero trials, subscriptions, or Store license gates.
/// </summary>
public sealed class FreeEditionEntitlement
{
    public static FreeEditionEntitlement Instance { get; } = new();

    private FreeEditionEntitlement() { }

    public string EditionName => "Float Pixel — Permanently Free Edition";
    public bool IsPermanentlyFree => true;
    public bool IsTrial => false;
    public bool HasTrialExpired => false;
    public bool RequiresPurchase => false;
    public bool RequiresStoreSignIn => false;
    public int? TrialDaysRemaining => null;

    /// <summary>
    /// Every ordinary application feature is permanently unlocked without payment.
    /// </summary>
    public bool IsFeatureUnlocked(string featureKey) => !string.IsNullOrWhiteSpace(featureKey);
}
