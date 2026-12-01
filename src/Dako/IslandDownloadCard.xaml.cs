using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dako.Icons;
using static Dako.ShellStrings;

namespace Dako;

internal partial class IslandDownloadCard : UserControl
{
    private readonly Action<DownloadAction> apply;
    private readonly MiddleEllipsisText filename = new(string.Empty) { VerticalAlignment = VerticalAlignment.Center };
    private IslandDownload? previous;
    private bool shelfAvailable;

    internal IslandDownloadCard(Action<DownloadAction> apply)
    {
        this.apply = apply;
        InitializeComponent();
        filename.SetResourceReference(FontFamilyProperty, "Font.Interface");
        filename.SetResourceReference(FontSizeProperty, "Font.Body");
        filename.SetResourceReference(ForegroundProperty, "Island.Label");
        Shelf.Content = IconRegistry.Create(Icon.Pin, 16, "Island.Label");
        Reveal.Content = IconRegistry.Create(Icon.Folder, 16, "Island.Label");
    }

    internal void Render(IslandDownload item, bool allowShelf)
    {
        if (previous == item && shelfAvailable == allowShelf)
            return;

        if (previous?.InProgress != item.InProgress)
        {
            Open.Content = null;
            PendingName.Content = null;
            if (item.InProgress) PendingName.Content = filename;
            else Open.Content = filename;
            StatusIcon.Content = IconRegistry.Create(item.InProgress ? Icon.ArrowDown : Icon.Check, 16,
                item.InProgress ? "Island.Label" : "Island.DownloadSuccess");
        }

        filename.FullText = item.DisplayName;
        ToolTip = item.Name;
        Open.Visibility = item.InProgress ? Visibility.Collapsed : Visibility.Visible;
        PendingName.Visibility = item.InProgress ? Visibility.Visible : Visibility.Collapsed;
        Reveal.Visibility = Open.Visibility;
        Shelf.Visibility = !item.InProgress && allowShelf ? Visibility.Visible : Visibility.Collapsed;
        Progress.Visibility = item.Active && item.InProgress ? Visibility.Visible : Visibility.Collapsed;
        StatusText.Text = item.InProgress ? item.Active ? Text("IslandDownloading") : string.Empty : Text("IslandDownloadSaved");
        SizeText.Text = !item.InProgress ? string.Empty : item.ReceivedBytes is > 0
            ? IslandDownloads.FormatBytes(item.ReceivedBytes.Value) : Text("IslandDownloadTotalUnknown");

        if (previous is null || previous.Name != item.Name || previous.DisplayName != item.DisplayName)
        {
            SetAction(Open, "open:" + item.Name, string.Format(Text("IslandDownloadOpenName"), item.Name));
            SetAction(Reveal, "reveal:" + item.Name, string.Format(Text("IslandDownloadRevealName"), item.Name));
            SetAction(Shelf, "shelf:" + item.Name, string.Format(Text("IslandDownloadAddToShelf"), item.DisplayName));
        }
        previous = item;
        shelfAvailable = allowShelf;
    }

    internal Button? ButtonWithKey(string key) =>
        VisibleMatch(Open, key) ?? VisibleMatch(Reveal, key) ?? VisibleMatch(Shelf, key);

    private static Button? VisibleMatch(Button button, string key) =>
        button.Visibility == Visibility.Visible && Equals(button.Tag, key) ? button : null;

    private static void SetAction(Button button, string key, string label)
    {
        button.Tag = key;
        button.ToolTip = label;
        AutomationProperties.SetName(button, label);
    }

    private void OpenFile(object sender, RoutedEventArgs args) => apply(DownloadAction.Open);
    private void RevealFile(object sender, RoutedEventArgs args) => apply(DownloadAction.Reveal);
    private void AddToShelf(object sender, RoutedEventArgs args) => apply(DownloadAction.AddToShelf);
}
