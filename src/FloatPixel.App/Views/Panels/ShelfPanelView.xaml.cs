using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FloatPixel.Core.Localization;
using FloatPixel.Core.Services;
using FloatPixel.Helpers;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatPixel.Views.Panels;

public partial class ShelfPanelView : UserControl
{
    private LocalizationService? _lastLoc;
    private string _lastRenderSignature = string.Empty;
    private bool _wasEmpty = true;

    public event EventHandler? SendToPhoneClicked;
    public event EventHandler? ClearClicked;
    public event EventHandler<IReadOnlyList<string>>? AddFilesRequested;
    public event EventHandler<string>? OpenFileRequested;
    public event EventHandler<ShelfItem>? OpenFolderRequested;
    public event EventHandler<ShelfItem>? RemoveRequested;

    public ShelfPanelView()
    {
        InitializeComponent();
        IsVisibleChanged += OnVisibilityChanged;
    }

    private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
        {
            if (ShelfEmptyDropzone.Visibility == Visibility.Visible)
            {
                SmoothReveal.Reveal(ShelfEmptyDropzone, 0, 210, offsetY: 8.0, startScale: 0.97);
            }
            else if (ShelfList.Visibility == Visibility.Visible)
            {
                Dispatcher.InvokeAsync(AnimateShelfRows, System.Windows.Threading.DispatcherPriority.Loaded);
            }
        }
        else
        {
            SmoothReveal.SnapVisible(ShelfEmptyDropzone);
            SnapShelfRows();
        }
    }

    public void Refresh(IReadOnlyList<ShelfItem> items, LocalizationService loc)
    {
        _lastLoc = loc;
        ShelfTitleText.Text = loc.T("Shelf");
        SendToPhoneText.Text = loc.T("Send to phone");
        ClearBtn.Content = loc.T("Clear");
        ImportFilesBtn.ToolTip = loc.T("Add files...");
        DropTitleText.Text = loc.T("Drop files here");
        DropSubText.Text = loc.T("They wait here until you need them");

        bool empty = items.Count == 0;
        ClearBtn.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        if (empty)
        {
            ShelfCountText.Text = string.Empty;
            if (ShelfCountText.Visibility == Visibility.Visible)
            {
                SmoothReveal.HideAnimated(ShelfCountText, 140, offsetY: 2.0, endScale: 0.96);
            }
        }
        else
        {
            ShelfCountText.Text = items.Count == 1
                ? loc.T("{0} is on the shelf", items[0].FileName)
                : loc.T("The shelf holds {0} files", items.Count);
            if (ShelfCountText.Visibility != Visibility.Visible)
            {
                SmoothReveal.ShowAnimated(ShelfCountText, 180, offsetY: 4.0, startScale: 0.96, allowHitTest: false);
            }
        }

        string sig = string.Join("|", items.Select(i => $"{i.FullPath}:{i.SizeBytes}"));
        bool listChanged = !string.Equals(sig, _lastRenderSignature, StringComparison.Ordinal);
        bool stateChanged = _wasEmpty != empty;
        _wasEmpty = empty;

        if (IsVisible && IsLoaded && stateChanged)
        {
            SmoothReveal.CrossSwap(
                empty ? ShelfList : ShelfEmptyDropzone,
                empty ? ShelfEmptyDropzone : ShelfList,
                durationMs: 200,
                offsetY: 8.0);
        }
        else
        {
            ShelfEmptyDropzone.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            ShelfList.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
            if (!IsVisible || !IsLoaded)
            {
                SmoothReveal.SnapVisible(ShelfEmptyDropzone);
                SmoothReveal.SnapVisible(ShelfList);
            }
        }

        if (listChanged)
        {
            _lastRenderSignature = sig;
            ShelfList.ItemsSource = null;
            ShelfList.ItemsSource = items;
            if (IsVisible && IsLoaded && !empty)
            {
                Dispatcher.InvokeAsync(AnimateShelfRows, System.Windows.Threading.DispatcherPriority.Loaded);
            }
        }
    }

    private void AnimateShelfRows()
    {
        if (!IsVisible || !IsLoaded) return;
        int count = ShelfList.Items.Count;
        if (count == 0) return;

        var containers = new List<UIElement>(Math.Min(count, 16));
        for (int i = 0; i < count && containers.Count < 16; i++)
        {
            if (ShelfList.ItemContainerGenerator.ContainerFromIndex(i) is UIElement container)
            {
                containers.Add(container);
            }
        }
        SmoothReveal.StaggerElements(containers, stepMs: 18, maxTotalStaggerMs: 140, durationMs: 210, offsetY: 8.0, startScale: 0.97);
    }

    private void SnapShelfRows()
    {
        int count = ShelfList.Items.Count;
        for (int i = 0; i < count; i++)
        {
            if (ShelfList.ItemContainerGenerator.ContainerFromIndex(i) is UIElement container)
            {
                SmoothReveal.SnapVisible(container);
            }
        }
    }

    private void SendToPhoneBtn_Click(object sender, RoutedEventArgs e) => SendToPhoneClicked?.Invoke(this, EventArgs.Empty);
    private void ClearBtn_Click(object sender, RoutedEventArgs e) => ClearClicked?.Invoke(this, EventArgs.Empty);
    private void ImportFilesBtn_Click(object sender, RoutedEventArgs e) => PickFilesToAdd();
    private void Dropzone_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => PickFilesToAdd();

    private void PickFilesToAdd()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Multiselect = true,
            Title = _lastLoc?.T("Add files to shelf") ?? "Add files to shelf"
        };
        if (dlg.ShowDialog() == true && dlg.FileNames.Length > 0)
        {
            AddFilesRequested?.Invoke(this, dlg.FileNames);
        }
    }

    private void ShelfList_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ShelfList.SelectedItem is ShelfItem item)
        {
            OpenFileRequested?.Invoke(this, item.FullPath);
        }
    }

    private void RowOpenFolderBtn_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn)
        {
            btn.ToolTip = _lastLoc?.T("Open file location") ?? "Open file location";
        }
    }

    private void RowRemoveBtn_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn)
        {
            btn.ToolTip = _lastLoc?.T("Remove") ?? "Remove";
        }
    }

    private void RowOpenFolderBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is ShelfItem item)
        {
            e.Handled = true;
            OpenFolderRequested?.Invoke(this, item);
        }
    }

    private void RowRemoveBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is ShelfItem item)
        {
            e.Handled = true;
            RemoveRequested?.Invoke(this, item);
        }
    }
}
