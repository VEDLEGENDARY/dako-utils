using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dako.Icons;

namespace Dako;

internal enum DownloadAction { Open, Reveal, AddToShelf }

internal partial class IslandDownloadsPage : UserControl
{
    private readonly Action chooseFolder;
    private readonly Action clearFolder;
    private readonly Action restoreFocus;
    private readonly Action<DownloadAction, string, int> apply;
    private readonly Dictionary<string, IslandDownloadCard> cards = new(StringComparer.Ordinal);
    private int folderGeneration = -1;

    internal IslandDownloadsPage(Action chooseFolder, Action clearFolder, Action restoreFocus,
        Action<DownloadAction, string, int> apply)
    {
        this.chooseFolder = chooseFolder;
        this.clearFolder = clearFolder;
        this.restoreFocus = restoreFocus;
        this.apply = apply;
        InitializeComponent();
    }

    internal void Render(string folder, int generation, bool unavailable, IReadOnlyList<IslandDownload>? downloads, bool allowShelf)
    {
        var focused = Rows.IsKeyboardFocusWithin && Keyboard.FocusedElement is Button { Tag: string tag } ? tag : null;
        bool ready = folder.Length != 0 && !unavailable;
        bool hasFiles = ready && downloads is { Count: > 0 };
        if (folderGeneration != generation || !hasFiles)
        {
            folderGeneration = generation;
            cards.Clear();
            Rows.Children.Clear();
        }

        EmptyState.Visibility = hasFiles ? Visibility.Collapsed : Visibility.Visible;
        Rows.Visibility = hasFiles ? Visibility.Visible : Visibility.Collapsed;
        if (!hasFiles)
        {
            string status = unavailable ? "IslandDownloadFolderUnavailable" : !ready ? "IslandDownloadChooseHint" :
                downloads is null ? "IslandDownloadChecking" : "IslandDownloadEmpty";
            var text = ShellStrings.Text(status);
            if (StatusText.Text != text)
            {
                StatusIcon.Content = IconRegistry.Create(unavailable ? Icon.Info : Icon.ArrowDown, 26,
                    unavailable ? "Island.TimerInk" : "Island.LabelSecondary");
                StatusText.Text = text;
            }
            Choose.Visibility = !ready ? Visibility.Visible : Visibility.Collapsed;
            Clear.Visibility = unavailable ? Visibility.Visible : Visibility.Collapsed;
            if (focused is not null && (!Choose.IsVisible || !Choose.Focus()))
                restoreFocus();
            return;
        }

        var desired = downloads!.Select(item => item.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var item in cards.Where(item => !desired.Contains(item.Key)).ToArray())
        {
            Rows.Children.Remove(item.Value);
            cards.Remove(item.Key);
        }
        Button? replacement = null;
        for (int index = 0; index < downloads!.Count; index++)
        {
            var download = downloads[index];
            if (!cards.TryGetValue(download.Name, out var card))
                cards.Add(download.Name, card = new IslandDownloadCard(action => apply(action, download.Name, generation)));
            card.Render(download, allowShelf);
            if (Rows.Children.IndexOf(card) != index)
            {
                Rows.Children.Remove(card);
                Rows.Children.Insert(index, card);
            }
            if (focused is not null && replacement is null)
                replacement = card.ButtonWithKey(focused);
        }
        if (focused is not null && replacement?.IsKeyboardFocused != true && replacement?.Focus() != true)
            restoreFocus();
    }

    private void ChooseFolder(object sender, RoutedEventArgs args) => chooseFolder();
    private void ClearFolder(object sender, RoutedEventArgs args) => clearFolder();
}
