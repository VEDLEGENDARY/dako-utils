using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Dako;

internal sealed record IslandFeedRow(string Title, string? Detail = null);
internal sealed record IslandFeedContent(string StatusKey, IslandFeedRow[] Rows, string? ActionKey = null, Action? Action = null);

internal partial class IslandFeedView : UserControl
{
    private Action? action;

    internal IslandFeedView() => InitializeComponent();

    internal void Present(IslandFeedContent content)
    {
        StatusText.Text = ShellStrings.Text(content.StatusKey);
        StatusCard.Visibility = content.Rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Rows.Visibility = content.Rows.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (Rows.ItemsSource is not IslandFeedRow[] previous || !previous.SequenceEqual(content.Rows))
            Rows.ItemsSource = content.Rows;
        action = content.Action;
        PrimaryAction.Content = content.ActionKey is { } key ? ShellStrings.Text(key) : string.Empty;
        PrimaryAction.Visibility = action is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void InvokePrimary(object sender, RoutedEventArgs args) => action?.Invoke();
}
