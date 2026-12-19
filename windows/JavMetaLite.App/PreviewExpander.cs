using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace JavMetaLite.App;

internal sealed class PreviewExpander : Expander
{
    public PreviewExpander() => AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(Header_Click));

    // Reveal the first few lines for rows near the bottom. Bulk expansion and recycling must not scroll.
    private void Header_Click(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not ToggleButton { IsChecked: true }) return;
        var item = DataContext;
        Dispatcher.InvokeAsync(() =>
        {
            if (IsVisible && IsExpanded && DataContext == item)
                BringIntoView(new Rect(0, 0, ActualWidth, Math.Min(ActualHeight, 120)));
        }, DispatcherPriority.Loaded);
    }
}
