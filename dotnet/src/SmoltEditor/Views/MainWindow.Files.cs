using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SmoltEditor.ViewModels;

namespace SmoltEditor.Views;

// The Files panel's keys, context menu and scrolling.
public partial class MainWindow
{
    private FileNode? SelectedFileNode =>
        FileTree.SelectedItem is FileNode { IsPlaceholder: false } node ? node : null;

    // The rows whose children are already watched, and how each row is tied to its node.
    private readonly HashSet<ItemsControl> watchedRows = [];
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<
        TreeViewItem,
        Action
    > rowUnbinders = new();

    /// <summary>
    /// Keeps each row's open or closed state and its <see cref="FileNode.IsExpanded"/> the same,
    /// both ways: the node changes when the user opens a folder, and the row when the view model
    /// opens one (to reveal a file, or to keep folders open after a rescan).
    /// </summary>
    private void SyncFolderRows(ItemsControl parent)
    {
        if (!watchedRows.Add(parent))
            return;

        parent.ContainerPrepared += (_, e) =>
        {
            if (e.Container is TreeViewItem row && parent.ItemFromContainer(row) is FileNode node)
                BindRow(row, node);
        };
        parent.ContainerClearing += (_, e) =>
        {
            if (
                e.Container is TreeViewItem row
                && rowUnbinders.TryGetValue(row, out Action? unbind)
            )
                unbind();
        };
    }

    private void BindRow(TreeViewItem row, FileNode node)
    {
        if (rowUnbinders.TryGetValue(row, out Action? previous))
            previous();

        row.SetCurrentValue(TreeViewItem.IsExpandedProperty, node.IsExpanded);

        void FromNode(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(FileNode.IsExpanded) && row.IsExpanded != node.IsExpanded)
                row.SetCurrentValue(TreeViewItem.IsExpandedProperty, node.IsExpanded);
        }

        void FromRow(object? sender, Avalonia.AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == TreeViewItem.IsExpandedProperty)
                node.IsExpanded = row.IsExpanded;
        }

        node.PropertyChanged += FromNode;
        row.PropertyChanged += FromRow;
        rowUnbinders.AddOrUpdate(row, () =>
        {
            node.PropertyChanged -= FromNode;
            row.PropertyChanged -= FromRow;
            rowUnbinders.Remove(row);
        });

        // A folder's own rows appear when it opens.
        SyncFolderRows(row);
    }

    /// <summary>
    /// Keys while the list has the focus: Enter opens, F2 renames, Delete deletes, Ctrl+N and
    /// Ctrl+Shift+N make a file or folder, and Alt+Up shows the folder above. The arrow keys move
    /// and open folders as in any tree.
    /// </summary>
    private void OnFileTreeKeyDown(object? sender, KeyEventArgs e)
    {
        FileNode? node = SelectedFileNode;
        System.Windows.Input.ICommand? command = (e.Key, e.KeyModifiers) switch
        {
            (Key.Enter, KeyModifiers.None) => ViewModel.OpenFileNodeCommand,
            (Key.F2, KeyModifiers.None) => ViewModel.RenameFileCommand,
            (Key.Delete, KeyModifiers.None) => ViewModel.DeleteFileCommand,
            (Key.N, KeyModifiers.Control) => ViewModel.NewFileCommand,
            (Key.N, KeyModifiers.Control | KeyModifiers.Shift) => ViewModel.NewFolderCommand,
            (Key.Up, KeyModifiers.Alt) => ViewModel.FolderUpCommand,
            _ => null,
        };
        if (command == null)
            return;

        // The menu bar would take Alt+Up as the start of a menu shortcut.
        e.Handled = true;
        if (command.CanExecute(node))
            command.Execute(node);
    }

    private void OnFileTreeContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (!ViewModel.HasFolder)
            return;

        // On an entry the menu is about that entry; in the empty space below, about the folder itself.
        FileNode? node =
            (e.Source as Control)?.FindAncestorOfType<TreeViewItem>(includeSelf: true)?.DataContext
            as FileNode;
        if (node is { IsPlaceholder: true })
            node = null;
        if (node != null)
            FileTree.SetCurrentValue(TreeView.SelectedItemProperty, node);

        FileMenu(node).Open(FileTree);
        e.Handled = true;
    }

    /// <summary>The menu for an entry of the Files panel, or for the folder when there is none.</summary>
    internal ContextMenu FileMenu(FileNode? node)
    {
        List<Control> items =
        [
            Item("New file", ViewModel.NewFileCommand, node, "Ctrl+N"),
            Item("New folder", ViewModel.NewFolderCommand, node, "Ctrl+Shift+N"),
        ];

        if (node != null)
        {
            items.Add(new Separator());
            if (!node.IsFolder)
                items.Add(Item("Open", ViewModel.OpenFileNodeCommand, node, "Enter"));
            items.Add(Item("Rename...", ViewModel.RenameFileCommand, node, "F2"));
            items.Add(Item("Delete", ViewModel.DeleteFileCommand, node, "Delete"));
            if (node.IsFolder)
            {
                items.Add(new Separator());
                items.Add(Item("Show only this folder", ViewModel.OpenAsRootCommand, node));
            }
        }

        return new ContextMenu { ItemsSource = items };
    }

    /// <summary>Scrolls the Files panel to an entry, once the folders above it have opened, and focuses it.</summary>
    private void RevealFile(FileNode node)
    {
        // SetCurrentValue keeps the binding that has the selection follow the open script.
        FileTree.SetCurrentValue(TreeView.SelectedItemProperty, node);
        Dispatcher.UIThread.Post(
            () =>
            {
                if (FindContainer(FileTree, node) is not { } container)
                    return;

                container.BringIntoView();
                container.Focus();
            },
            DispatcherPriority.Loaded
        );
    }

    /// <summary>Finds an entry's row, looking down through the open folders.</summary>
    private static TreeViewItem? FindContainer(ItemsControl parent, FileNode node)
    {
        foreach (object? item in parent.Items)
        {
            if (parent.ContainerFromItem(item!) is not TreeViewItem container)
                continue;
            if (item == node)
                return container;
            if (
                item is FileNode { IsFolder: true, IsExpanded: true }
                && FindContainer(container, node) is { } found
            )
                return found;
        }

        return null;
    }
}
