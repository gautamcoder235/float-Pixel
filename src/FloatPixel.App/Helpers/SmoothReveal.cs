using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;

namespace FloatPixel.Helpers;

/// <summary>
/// Centralized, GPU-composited entrance/exit/stagger animation utilities for Float Pixel.
/// Targets only <see cref="UIElement.OpacityProperty"/> and <see cref="UIElement.RenderTransformProperty"/>
/// (<see cref="TranslateTransform"/> / <see cref="ScaleTransform"/>), preserving existing transforms
/// and honoring <see cref="ReduceMotion"/>.
/// </summary>
public static class SmoothReveal
{
    private const int TargetFrameRate = 120;

    private static readonly ExponentialEase EaseOut = CreateFrozenEase(new ExponentialEase
    {
        Exponent = 4.5,
        EasingMode = EasingMode.EaseOut
    });

    private static readonly ExponentialEase EaseIn = CreateFrozenEase(new ExponentialEase
    {
        Exponent = 3.5,
        EasingMode = EasingMode.EaseIn
    });

    private static readonly CubicEase CubicEaseOut = CreateFrozenEase(new CubicEase
    {
        EasingMode = EasingMode.EaseOut
    });

    private static readonly DependencyProperty EntranceTranslateProperty =
        DependencyProperty.RegisterAttached(
            "EntranceTranslate",
            typeof(TranslateTransform),
            typeof(SmoothReveal),
            new PropertyMetadata(null));

    private static readonly DependencyProperty EntranceScaleProperty =
        DependencyProperty.RegisterAttached(
            "EntranceScale",
            typeof(ScaleTransform),
            typeof(SmoothReveal),
            new PropertyMetadata(null));

    private static readonly DependencyProperty RevealGenerationProperty =
        DependencyProperty.RegisterAttached(
            "RevealGeneration",
            typeof(int),
            typeof(SmoothReveal),
            new PropertyMetadata(0));

    private static int _popupsHooked;

    /// <summary>
    /// Synchronized from <c>NotchSettings.ReduceMotion</c>; when <c>true</c>, transitions snap cleanly.
    /// </summary>
    public static bool ReduceMotion { get; set; }

    private static T CreateFrozenEase<T>(T ease) where T : Freezable
    {
        ease.Freeze();
        return ease;
    }

    private static int NextGeneration(DependencyObject target)
    {
        int next = unchecked((int)target.GetValue(RevealGenerationProperty) + 1);
        target.SetValue(RevealGenerationProperty, next);
        return next;
    }

    private static int GetGeneration(DependencyObject target)
        => (int)target.GetValue(RevealGenerationProperty);

    /// <summary>
    /// Registers global <see cref="EventManager.RegisterClassHandler"/> hooks so all
    /// <see cref="System.Windows.Controls.ContextMenu"/> and <see cref="System.Windows.Controls.ToolTip"/>
    /// popups enter smoothly with GPU-composited fade + scale + slide.
    /// </summary>
    public static void RegisterGlobalPopupAnimations()
    {
        if (Interlocked.CompareExchange(ref _popupsHooked, 1, 0) != 0)
        {
            return;
        }

        EventManager.RegisterClassHandler(
            typeof(System.Windows.Controls.ContextMenu),
            System.Windows.Controls.ContextMenu.OpenedEvent,
            new RoutedEventHandler(OnContextMenuOpened));

        EventManager.RegisterClassHandler(
            typeof(System.Windows.Controls.ToolTip),
            System.Windows.Controls.ToolTip.OpenedEvent,
            new RoutedEventHandler(OnToolTipOpened));
    }

    private static void OnContextMenuOpened(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.ContextMenu menu)
        {
            Reveal(menu, delayMs: 0, durationMs: 185, offsetY: -5.0, offsetX: 0.0, startScale: 0.94, origin: new System.Windows.Point(0.5, 0.15));
        }
    }

    private static void OnToolTipOpened(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.ToolTip tip)
        {
            Reveal(tip, delayMs: 0, durationMs: 165, offsetY: 4.0, offsetX: 0.0, startScale: 0.95, origin: new System.Windows.Point(0.5, 0.5));
        }
    }

    /// <summary>
    /// Smoothly reveals an element via GPU-composited opacity, translation, and scale.
    /// Preserves any existing <see cref="UIElement.RenderTransform"/> by composing inside a <see cref="TransformGroup"/>,
    /// and avoids clobbering <see cref="ButtonBase.RenderTransform"/> when a button style drives <c>IsPressed</c> scaling.
    /// </summary>
    public static void Reveal(
        UIElement? element,
        int delayMs = 0,
        int durationMs = 220,
        double offsetY = 10.0,
        double offsetX = 0.0,
        double startScale = 0.96,
        System.Windows.Point? origin = null)
    {
        if (element is null) return;

        if (ReduceMotion)
        {
            SnapVisible(element);
            return;
        }

        int gen = NextGeneration(element);
        var duration = TimeSpan.FromMilliseconds(Math.Max(60, durationMs));
        TimeSpan beginTime = delayMs > 0 ? TimeSpan.FromMilliseconds(delayMs) : TimeSpan.Zero;

        element.Opacity = 0.0;
        var opAnim = new DoubleAnimation(0.0, 1.0, duration)
        {
            BeginTime = beginTime,
            EasingFunction = EaseOut
        };
        Timeline.SetDesiredFrameRate(opAnim, TargetFrameRate);
        opAnim.Completed += (_, _) =>
        {
            if (GetGeneration(element) != gen) return;
            element.Opacity = 1.0;
            element.BeginAnimation(UIElement.OpacityProperty, null);
        };
        element.BeginAnimation(UIElement.OpacityProperty, opAnim, HandoffBehavior.SnapshotAndReplace);

        // Styled buttons in Controls.xaml use Style.Triggers on RenderTransform for IsPressed feedback;
        // animate their inner Content element instead of overwriting ButtonBase.RenderTransform.
        UIElement? transformTarget = element;
        double effectiveScale = startScale;
        if (element is ButtonBase)
        {
            if (element is System.Windows.Controls.ContentControl cc &&
                cc.Content is UIElement contentEl &&
                contentEl is not ButtonBase)
            {
                transformTarget = contentEl;
                effectiveScale = 1.0;
            }
            else
            {
                transformTarget = null;
            }
        }

        if (transformTarget is null) return;

        var (translate, scale) = EnsureEntranceTransforms(transformTarget, origin);

        if (Math.Abs(offsetX) > 0.01)
        {
            translate.X = offsetX;
            var xAnim = new DoubleAnimation(offsetX, 0.0, duration)
            {
                BeginTime = beginTime,
                EasingFunction = EaseOut
            };
            Timeline.SetDesiredFrameRate(xAnim, TargetFrameRate);
            xAnim.Completed += (_, _) =>
            {
                if (GetGeneration(element) != gen) return;
                translate.X = 0.0;
                translate.BeginAnimation(TranslateTransform.XProperty, null);
            };
            translate.BeginAnimation(TranslateTransform.XProperty, xAnim, HandoffBehavior.SnapshotAndReplace);
        }
        else
        {
            translate.BeginAnimation(TranslateTransform.XProperty, null);
            translate.X = 0.0;
        }

        if (Math.Abs(offsetY) > 0.01)
        {
            translate.Y = offsetY;
            var yAnim = new DoubleAnimation(offsetY, 0.0, duration)
            {
                BeginTime = beginTime,
                EasingFunction = EaseOut
            };
            Timeline.SetDesiredFrameRate(yAnim, TargetFrameRate);
            yAnim.Completed += (_, _) =>
            {
                if (GetGeneration(element) != gen) return;
                translate.Y = 0.0;
                translate.BeginAnimation(TranslateTransform.YProperty, null);
            };
            translate.BeginAnimation(TranslateTransform.YProperty, yAnim, HandoffBehavior.SnapshotAndReplace);
        }
        else
        {
            translate.BeginAnimation(TranslateTransform.YProperty, null);
            translate.Y = 0.0;
        }

        if (Math.Abs(effectiveScale - 1.0) > 0.001)
        {
            scale.ScaleX = effectiveScale;
            scale.ScaleY = effectiveScale;

            var sxAnim = new DoubleAnimation(effectiveScale, 1.0, duration)
            {
                BeginTime = beginTime,
                EasingFunction = EaseOut
            };
            var syAnim = new DoubleAnimation(effectiveScale, 1.0, duration)
            {
                BeginTime = beginTime,
                EasingFunction = EaseOut
            };
            Timeline.SetDesiredFrameRate(sxAnim, TargetFrameRate);
            Timeline.SetDesiredFrameRate(syAnim, TargetFrameRate);
            sxAnim.Completed += (_, _) =>
            {
                if (GetGeneration(element) != gen) return;
                scale.ScaleX = 1.0;
                scale.ScaleY = 1.0;
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, sxAnim, HandoffBehavior.SnapshotAndReplace);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, syAnim, HandoffBehavior.SnapshotAndReplace);
        }
        else
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            scale.ScaleX = 1.0;
            scale.ScaleY = 1.0;
        }
    }

    /// <summary>
    /// Smoothly fades an element's opacity in without altering its <see cref="UIElement.RenderTransform"/>.
    /// </summary>
    public static void FadeIn(UIElement? element, int delayMs = 0, int durationMs = 190, double fromOpacity = 0.0)
    {
        if (element is null) return;

        if (ReduceMotion)
        {
            NextGeneration(element);
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = 1.0;
            return;
        }

        int gen = NextGeneration(element);
        element.Opacity = fromOpacity;
        var anim = new DoubleAnimation(fromOpacity, 1.0, TimeSpan.FromMilliseconds(Math.Max(60, durationMs)))
        {
            BeginTime = delayMs > 0 ? TimeSpan.FromMilliseconds(delayMs) : TimeSpan.Zero,
            EasingFunction = CubicEaseOut
        };
        Timeline.SetDesiredFrameRate(anim, TargetFrameRate);
        anim.Completed += (_, _) =>
        {
            if (GetGeneration(element) != gen) return;
            element.Opacity = 1.0;
            element.BeginAnimation(UIElement.OpacityProperty, null);
        };
        element.BeginAnimation(UIElement.OpacityProperty, anim, HandoffBehavior.SnapshotAndReplace);
    }

    /// <summary>
    /// Gently cross-fades and micro-scales an <see cref="System.Windows.Controls.Image"/> when its source changes.
    /// </summary>
    public static void PulseImageChange(System.Windows.Controls.Image? image, int durationMs = 230)
    {
        if (image is null) return;

        if (ReduceMotion)
        {
            SnapVisible(image);
            return;
        }

        int gen = NextGeneration(image);
        var duration = TimeSpan.FromMilliseconds(Math.Max(80, durationMs));

        image.Opacity = 0.30;
        var opAnim = new DoubleAnimation(0.30, 1.0, duration) { EasingFunction = EaseOut };
        Timeline.SetDesiredFrameRate(opAnim, TargetFrameRate);
        opAnim.Completed += (_, _) =>
        {
            if (GetGeneration(image) != gen) return;
            image.Opacity = 1.0;
            image.BeginAnimation(UIElement.OpacityProperty, null);
        };
        image.BeginAnimation(UIElement.OpacityProperty, opAnim, HandoffBehavior.SnapshotAndReplace);

        var (_, scale) = EnsureEntranceTransforms(image, new System.Windows.Point(0.5, 0.5));
        scale.ScaleX = 0.94;
        scale.ScaleY = 0.94;
        var sxAnim = new DoubleAnimation(0.94, 1.0, duration) { EasingFunction = EaseOut };
        var syAnim = new DoubleAnimation(0.94, 1.0, duration) { EasingFunction = EaseOut };
        Timeline.SetDesiredFrameRate(sxAnim, TargetFrameRate);
        Timeline.SetDesiredFrameRate(syAnim, TargetFrameRate);
        sxAnim.Completed += (_, _) =>
        {
            if (GetGeneration(image) != gen) return;
            scale.ScaleX = 1.0;
            scale.ScaleY = 1.0;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, sxAnim, HandoffBehavior.SnapshotAndReplace);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, syAnim, HandoffBehavior.SnapshotAndReplace);
    }

    /// <summary>
    /// Sets <see cref="UIElement.Visibility"/> to <see cref="Visibility.Visible"/> and plays a smooth entrance.
    /// Cancels any pending <see cref="HideAnimated"/> collapse on the same element.
    /// </summary>
    public static void ShowAnimated(
        UIElement? element,
        int durationMs = 220,
        double offsetY = 10.0,
        double startScale = 0.96,
        bool allowHitTest = true)
    {
        if (element is null) return;

        element.Visibility = Visibility.Visible;
        element.IsHitTestVisible = allowHitTest;

        if (ReduceMotion || !element.IsVisible)
        {
            SnapVisible(element);
            return;
        }

        Reveal(element, delayMs: 0, durationMs: durationMs, offsetY: offsetY, offsetX: 0.0, startScale: startScale);
    }

    /// <summary>
    /// Smoothly animates an element out and sets <see cref="UIElement.Visibility"/> to <paramref name="hiddenState"/>
    /// upon completion (unless superseded by a subsequent <see cref="ShowAnimated"/> call).
    /// </summary>
    public static void HideAnimated(
        UIElement? element,
        int durationMs = 170,
        double offsetY = 6.0,
        double endScale = 0.97,
        Visibility hiddenState = Visibility.Collapsed)
    {
        if (element is null) return;

        if (element.Visibility == hiddenState && element.Opacity <= 0.01)
        {
            NextGeneration(element);
            element.IsHitTestVisible = false;
            return;
        }

        element.IsHitTestVisible = false;

        if (ReduceMotion || !element.IsVisible)
        {
            NextGeneration(element);
            ClearEntranceAnimations(element);
            element.Opacity = 1.0;
            element.Visibility = hiddenState;
            return;
        }

        int gen = NextGeneration(element);
        var duration = TimeSpan.FromMilliseconds(Math.Max(60, durationMs));

        var opAnim = new DoubleAnimation(0.0, duration) { EasingFunction = EaseIn };
        Timeline.SetDesiredFrameRate(opAnim, TargetFrameRate);
        opAnim.Completed += (_, _) =>
        {
            if (GetGeneration(element) != gen) return;
            element.BeginAnimation(UIElement.OpacityProperty, null);
            ClearEntranceAnimations(element);
            element.Visibility = hiddenState;
            element.Opacity = 1.0;
        };
        element.BeginAnimation(UIElement.OpacityProperty, opAnim, HandoffBehavior.SnapshotAndReplace);

        if (element is ButtonBase) return;

        var (translate, scale) = EnsureEntranceTransforms(element, null);
        if (Math.Abs(offsetY) > 0.01)
        {
            var yAnim = new DoubleAnimation(offsetY, duration) { EasingFunction = EaseIn };
            Timeline.SetDesiredFrameRate(yAnim, TargetFrameRate);
            translate.BeginAnimation(TranslateTransform.YProperty, yAnim, HandoffBehavior.SnapshotAndReplace);
        }
        if (Math.Abs(endScale - 1.0) > 0.001)
        {
            var sxAnim = new DoubleAnimation(endScale, duration) { EasingFunction = EaseIn };
            var syAnim = new DoubleAnimation(endScale, duration) { EasingFunction = EaseIn };
            Timeline.SetDesiredFrameRate(sxAnim, TargetFrameRate);
            Timeline.SetDesiredFrameRate(syAnim, TargetFrameRate);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, sxAnim, HandoffBehavior.SnapshotAndReplace);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, syAnim, HandoffBehavior.SnapshotAndReplace);
        }
    }

    /// <summary>
    /// Smoothly transitions between two mutually exclusive views without an abrupt snap.
    /// </summary>
    public static void CrossSwap(
        UIElement? outgoing,
        UIElement? incoming,
        int durationMs = 200,
        double offsetY = 6.0,
        Visibility outgoingHiddenState = Visibility.Collapsed)
    {
        if (outgoing is not null && !ReferenceEquals(outgoing, incoming))
        {
            HideAnimated(outgoing, Math.Max(120, durationMs - 40), offsetY * 0.6, endScale: 0.98, hiddenState: outgoingHiddenState);
        }
        if (incoming is not null)
        {
            ShowAnimated(incoming, durationMs, offsetY, startScale: 0.97);
        }
    }

    /// <summary>
    /// Staggers all visible children of a <see cref="System.Windows.Controls.Panel"/>, automatically capping
    /// per-item delay so large lists finish cascading within <paramref name="maxTotalStaggerMs"/>.
    /// </summary>
    public static void StaggerChildren(
        System.Windows.Controls.Panel? container,
        int stepMs = 16,
        int maxTotalStaggerMs = 150,
        int durationMs = 215,
        double offsetY = 10.0,
        double startScale = 0.96)
    {
        if (container is null) return;
        var visible = new List<UIElement>(container.Children.Count);
        foreach (UIElement child in container.Children)
        {
            if (child.Visibility == Visibility.Visible)
            {
                visible.Add(child);
            }
        }
        StaggerElements(visible, stepMs, maxTotalStaggerMs, durationMs, offsetY, startScale);
    }

    /// <summary>
    /// Staggers a sequence of elements with capped total cascade duration.
    /// </summary>
    public static void StaggerElements(
        IReadOnlyList<UIElement> elements,
        int stepMs = 18,
        int maxTotalStaggerMs = 150,
        int durationMs = 215,
        double offsetY = 10.0,
        double startScale = 0.96)
    {
        int count = elements.Count;
        if (count == 0) return;

        if (ReduceMotion)
        {
            for (int i = 0; i < count; i++)
            {
                SnapVisible(elements[i]);
            }
            return;
        }

        double effectiveStep = count <= 1
            ? 0.0
            : Math.Min(stepMs, (double)maxTotalStaggerMs / (count - 1));

        for (int i = 0; i < count; i++)
        {
            int delay = (int)Math.Round(i * effectiveStep);
            Reveal(elements[i], delayMs: delay, durationMs: durationMs, offsetY: offsetY, offsetX: 0.0, startScale: startScale);
        }
    }

    /// <summary>
    /// Immediately cancels entrance animations on <paramref name="element"/> and ensures it is at full opacity and identity transform.
    /// </summary>
    public static void SnapVisible(UIElement? element)
    {
        if (element is null) return;
        NextGeneration(element);
        element.BeginAnimation(UIElement.OpacityProperty, null);
        element.Opacity = 1.0;
        ClearEntranceAnimations(element);
    }

    /// <summary>
    /// Immediately snaps all children of a <see cref="System.Windows.Controls.Panel"/> to full opacity and identity transform.
    /// </summary>
    public static void SnapChildren(System.Windows.Controls.Panel? container)
    {
        if (container is null) return;
        foreach (UIElement child in container.Children)
        {
            SnapVisible(child);
        }
    }

    private static void ClearEntranceAnimations(UIElement element)
    {
        UIElement transformTarget = element;
        if (element is ButtonBase &&
            element is System.Windows.Controls.ContentControl cc &&
            cc.Content is UIElement contentEl &&
            contentEl is not ButtonBase)
        {
            transformTarget = contentEl;
        }
        else if (element is ButtonBase)
        {
            return;
        }

        if (transformTarget.GetValue(EntranceTranslateProperty) is TranslateTransform translate)
        {
            translate.BeginAnimation(TranslateTransform.XProperty, null);
            translate.BeginAnimation(TranslateTransform.YProperty, null);
            translate.X = 0.0;
            translate.Y = 0.0;
        }
        if (transformTarget.GetValue(EntranceScaleProperty) is ScaleTransform scale)
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            scale.ScaleX = 1.0;
            scale.ScaleY = 1.0;
        }
    }

    private static (TranslateTransform Translate, ScaleTransform Scale) EnsureEntranceTransforms(
        UIElement element,
        System.Windows.Point? origin)
    {
        var existingTranslate = element.GetValue(EntranceTranslateProperty) as TranslateTransform;
        var existingScale = element.GetValue(EntranceScaleProperty) as ScaleTransform;

        if (existingTranslate is not null &&
            existingScale is not null &&
            element.RenderTransform is TransformGroup existingGroup &&
            existingGroup.Children.Contains(existingTranslate) &&
            existingGroup.Children.Contains(existingScale))
        {
            return (existingTranslate, existingScale);
        }

        var scale = existingScale ?? new ScaleTransform(1.0, 1.0);
        var translate = existingTranslate ?? new TranslateTransform(0.0, 0.0);

        if (origin.HasValue)
        {
            element.RenderTransformOrigin = origin.Value;
        }
        else if (element.RenderTransform is null || ReferenceEquals(element.RenderTransform, Transform.Identity))
        {
            element.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
        }

        var current = element.RenderTransform;
        if (current is null || ReferenceEquals(current, Transform.Identity))
        {
            var group = new TransformGroup();
            group.Children.Add(scale);
            group.Children.Add(translate);
            element.RenderTransform = group;
        }
        else if (current is TransformGroup group)
        {
            if (group.IsFrozen)
            {
                group = group.Clone();
                element.RenderTransform = group;
            }
            if (!group.Children.Contains(scale)) group.Children.Add(scale);
            if (!group.Children.Contains(translate)) group.Children.Add(translate);
        }
        else
        {
            var mergedGroup = new TransformGroup();
            mergedGroup.Children.Add(current);
            mergedGroup.Children.Add(scale);
            mergedGroup.Children.Add(translate);
            element.RenderTransform = mergedGroup;
        }

        element.SetValue(EntranceTranslateProperty, translate);
        element.SetValue(EntranceScaleProperty, scale);
        return (translate, scale);
    }
}
