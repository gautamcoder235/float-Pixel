using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FloatPixel.Core.Localization;
using FloatPixel.Core.Services;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatPixel.Views.Panels;

public partial class ShelfPanelView : UserControl
{
    private LocalizationService? _lastLoc;

    public event EventHandler? SendToPhoneClicked;
    public event EventHandler? ClearClicked;
    public event EventHandler<string>? OpenFileRequested;
    public event EventHandler<ShelfItem>? OpenFolderRequested;
    public event EventHandler<ShelfItem>? RemoveRequested;

    public ShelfPanelView()
    {
        InitializeComponent();
    }

    public void Refresh(IReadOnlyList<ShelfItem> items, LocalizationService loc)
    {
        _lastLoc = loc;
        ShelfTitleText.Text = loc.T("Shelf");
        SendToPhoneText.Text = loc.T("Send to phone");
        ClearBtn.Content = loc.T("Clear");
        DropTitleText.Text = loc.T("Drop files here");
        DropSubText.Text = loc.T("They wait here until you need them");

        bool empty = items.Count == 0;
        if (empty)
        {
            ShelfCountText.Text = string.Empty;
            ShelfCountText.Visibility = Visibility.Collapsed;
        }
        else
        {
            ShelfCountText.Text = items.Count == 1
                ? loc.T("{0} is on the shelf", items[0].FileName)
                : loc.T("The shelf holds {0} files", items.Count);
            ShelfCountText.Visibility = Visibility.Visible;
        }

        ShelfEmptyDropzone.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        ShelfList.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        ShelfList.ItemsSource = null;
        ShelfList.ItemsSource = items;
    }

    private void SendToPhoneBtn_Click(object sender, RoutedEventArgs e) => SendToPhoneClicked?.Invoke(this, EventArgs.Empty);
    private void ClearBtn_Click(object sender, RoutedEventArgs e) => ClearClicked?.Invoke(this, EventArgs.Empty);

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
