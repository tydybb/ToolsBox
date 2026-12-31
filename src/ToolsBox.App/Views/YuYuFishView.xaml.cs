using System.Windows;
using System.Windows.Controls;
using ToolsBox.App.YuYuFish;

namespace ToolsBox.App.Views;

public partial class YuYuFishView : UserControl
{
    public YuYuFishView()
    {
        InitializeComponent();
        Loaded += (_, _) => Model?.SetActive(IsVisible);
        Unloaded += (_, _) => Model?.SetActive(false);
        IsVisibleChanged += (_, _) => { if (IsLoaded) Model?.SetActive(IsVisible); };
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is YuYuFishViewModel previous) previous.SetActive(false);
            if (IsLoaded) Model?.SetActive(IsVisible);
        };
    }
    private YuYuFishViewModel? Model => DataContext as YuYuFishViewModel;
}
