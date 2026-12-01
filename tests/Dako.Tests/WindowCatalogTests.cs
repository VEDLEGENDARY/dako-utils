namespace Dako.Tests;

public sealed class WindowCatalogTests
{
    [Fact]
    public void CloakAndUncloakChangeVisibilityWithoutClosingAWindow()
    {
        var catalog = new WindowCatalogState();
        var explorer = new DesktopWindow(new IntPtr(1), 100, "Explorer");
        var editor = new DesktopWindow(new IntPtr(2), 200, "Editor");
        Assert.True(catalog.Reconcile([explorer, editor]));
        Assert.True(catalog.Apply(WindowChange.Foreground, editor.Handle, editor).Changed);
        Assert.Equal(new[] { editor, explorer }, catalog.Snapshot());

        var cloaked = catalog.Apply(WindowChange.Cloak, editor.Handle);
        Assert.True(cloaked.Changed);
        Assert.Null(cloaked.Destroyed);
        Assert.Equal(explorer, Assert.Single(catalog.Snapshot()));

        var restored = catalog.Apply(WindowChange.Uncloak, editor.Handle, editor);
        Assert.True(restored.Changed);
        Assert.Null(restored.Destroyed);
        Assert.Equal(new[] { explorer, editor }, catalog.Snapshot());
    }

    [Fact]
    public void ActualDestructionRetainsHiddenIdentityButHandleReuseReplacesIt()
    {
        var catalog = new WindowCatalogState();
        var original = new DesktopWindow(new IntPtr(42), 200, "Original");
        catalog.Reconcile([original]);
        Assert.Null(catalog.Apply(WindowChange.Hide, original.Handle).Destroyed);
        var destroyed = catalog.Apply(WindowChange.Destroy, original.Handle);
        Assert.False(destroyed.Changed);
        Assert.Equal(original, destroyed.Destroyed);
        Assert.Null(catalog.Apply(WindowChange.Destroy, original.Handle).Destroyed);

        catalog.Reconcile([original]);
        catalog.Apply(WindowChange.Hide, original.Handle);
        var replacement = original with { ProcessId = 201, Title = "Replacement" };
        catalog.Apply(WindowChange.Show, replacement.Handle, replacement);
        Assert.Equal(replacement, Assert.Single(catalog.Snapshot()));
        Assert.Equal(replacement, catalog.Apply(WindowChange.Destroy, replacement.Handle).Destroyed);
    }

    [Fact]
    public void DesktopReconciliationPreservesTheRelativeOrderOfVisibleWindows()
    {
        var catalog = new WindowCatalogState();
        var one = new DesktopWindow(new IntPtr(1), 100, "First");
        var two = new DesktopWindow(new IntPtr(2), 200, "Second");
        var three = new DesktopWindow(new IntPtr(3), 300, "Third");
        catalog.Reconcile([one, two]);
        catalog.Apply(WindowChange.Foreground, two.Handle, two);
        Assert.False(catalog.Reconcile([one, two]));
        Assert.Equal(new[] { two, one }, catalog.Snapshot());

        Assert.True(catalog.Reconcile([three, two]));
        Assert.Equal(new[] { two, three }, catalog.Snapshot());
        Assert.Equal(one, catalog.Apply(WindowChange.Destroy, one.Handle).Destroyed);
    }
}
