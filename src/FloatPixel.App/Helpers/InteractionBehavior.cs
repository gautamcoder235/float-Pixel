using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;

namespace FloatPixel.Helpers;

/// <summary>
/// Event-driven WPF interaction helpers for semantic child/parent resolution and safe hit-target guards
/// without adding any timers, polling, or per-frame render work.
/// </summary>
public static class InteractionBehavior
{
    public static readonly DependencyProperty ShieldParentClickProperty =
        DependencyProperty.RegisterAttached(
            "ShieldParentClick",
            typeof(bool),
            typeof(InteractionBehavior),
            new PropertyMetadata(false, OnShieldParentClickChanged));

    private static readonly DependencyProperty SuppressUntilReleaseProperty =
        DependencyProperty.RegisterAttached(
            "SuppressUntilRelease",
            typeof(bool),
            typeof(InteractionBehavior),
            new PropertyMetadata(false));

    public static bool GetShieldParentClick(DependencyObject obj) => (bool)obj.GetValue(ShieldParentClickProperty);
    public static void SetShieldParentClick(DependencyObject obj, bool value) => obj.SetValue(ShieldParentClickProperty, value);

    private static void OnShieldParentClickChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ButtonBase parentBtn) return;

        parentBtn.PreviewMouseLeftButtonDown -= Parent_PreviewMouseLeftButtonDown;
        parentBtn.Click -= Parent_ClickGuard;

        if (e.NewValue is true)
        {
            parentBtn.PreviewMouseLeftButtonDown += Parent_PreviewMouseLeftButtonDown;
            parentBtn.Click += Parent_ClickGuard;
        }
    }

    private static void Parent_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ButtonBase parentBtn) return;

        // During slider/track capture or text editing, never interfere.
        if (Mouse.Captured is DependencyObject captured &&
            !ReferenceEquals(captured, parentBtn) &&
            !IsAncestorOf(parentBtn, captured))
        {
            parentBtn.SetValue(SuppressUntilReleaseProperty, false);
            return;
        }

        var owner = ResolveInteractiveOwner(e.OriginalSource as DependencyObject, stopAt: parentBtn);
        bool childOwnsClick = owner is not null && !ReferenceEquals(owner, parentBtn);
        parentBtn.SetValue(SuppressUntilReleaseProperty, childOwnsClick);
    }

    private static void Parent_ClickGuard(object sender, RoutedEventArgs e)
    {
        if (sender is not ButtonBase parentBtn) return;

        // If Click came from a nested interactive child or originated on a child press that slipped off by 1-2 DIPs,
        // prevent the enclosing tile button from firing an unintended toggle.
        if (!ReferenceEquals(e.OriginalSource, parentBtn) || (bool)parentBtn.GetValue(SuppressUntilReleaseProperty))
        {
            parentBtn.SetValue(SuppressUntilReleaseProperty, false);
            e.Handled = true;
        }
    }

    /// <summary>
    /// Walks up the visual tree from <paramref name="source"/> to find the innermost visible, enabled,
    /// hit-testable <see cref="ButtonBase"/> owning the hit, stopping at <paramref name="stopAt"/>.
    /// </summary>
    public static ButtonBase? ResolveInteractiveOwner(DependencyObject? source, DependencyObject? stopAt = null)
    {
        DependencyObject? cur = source;
        while (cur is not null)
        {
            if (cur is ButtonBase btn && btn.IsVisible && btn.IsEnabled && btn.IsHitTestVisible)
            {
                return btn;
            }
            if (ReferenceEquals(cur, stopAt)) break;
            cur = VisualTreeHelper.GetParent(cur);
        }
        return null;
    }

    /// <summary>
    /// Pure helper mirroring nested click shielding rules cleanly for unit-testable verification.
    /// </summary>
    public static bool ShouldParentSuppressClick(bool childOwnedInitialDown, bool eventOriginatedFromParent)
        => childOwnedInitialDown || !eventOriginatedFromParent;

    private static bool IsAncestorOf(DependencyObject potentialAncestor, DependencyObject? node)
    {
        while (node is not null)
        {
            if (ReferenceEquals(node, potentialAncestor)) return true;
            node = VisualTreeHelper.GetParent(node);
        }
        return false;
    }
}
