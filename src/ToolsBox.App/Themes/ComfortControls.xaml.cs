using System.Windows;
using System.Windows.Controls;

namespace ToolsBox.App.Themes;

public partial class ComfortControls : ResourceDictionary
{
    private void ClearSearch(object sender, RoutedEventArgs e)
    {
        var input = (TextBox)((Button)sender).TemplatedParent;
        input.Clear();
        input.Focus();
    }
}
