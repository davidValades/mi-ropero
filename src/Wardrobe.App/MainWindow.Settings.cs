using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Persistence.Sync;

namespace Wardrobe.App;

public partial class MainWindow
{
    private void RenderPendingChanges(IReadOnlyList<PendingSyncOperation> pending)
    {
        SettingsPendingChanges.Children.Clear();
        if (pending.Count == 0)
        {
            SettingsPendingChanges.Children.Add(new TextBlock { Text = "No hay cambios por enviar.", Foreground = (Brush)FindResource("MutedBrush") });
            return;
        }
        var garments = _store.GetAll(includeDeleted: true).ToDictionary(i => i.Id, StringComparer.Ordinal);
        var outfits = _store.GetOutfits().ToDictionary(o => o.Id, StringComparer.Ordinal);
        var groups = pending.OrderByDescending(p => p.Operation.ClientChangedAtUtc)
            .GroupBy(p => (p.Operation.EntityKind, p.Operation.EntityId)).ToArray();
        foreach (var group in groups.Take(30))
        {
            var operation = group.First().Operation;
            var photos = new StackPanel { Orientation = Orientation.Horizontal, Width = 128, Margin = new(0, 0, 16, 0) };
            var name = operation.EntityId; var kind = operation.EntityKind switch
            {
                SyncEntityKind.Garment => "Prenda", SyncEntityKind.Outfit => "Outfit", SyncEntityKind.Favorite => "Favorita",
                SyncEntityKind.Brand => "Marca", SyncEntityKind.Wear or SyncEntityKind.WearLook => "Uso registrado",
                _ => "Preferencia de conjunto"
            };
            IReadOnlyList<ClothingItem> pictured = [];
            if (operation.EntityKind == SyncEntityKind.Outfit && outfits.TryGetValue(operation.EntityId, out var outfit))
            { name = outfit.Name; pictured = outfit.ItemIds.Select(id => garments.GetValueOrDefault(id)).OfType<ClothingItem>().Take(3).ToArray(); }
            else if (operation.EntityKind is SyncEntityKind.Garment or SyncEntityKind.Favorite && garments.TryGetValue(operation.EntityId, out var item))
            { name = $"{item.Id} · {ItemRow.TitleFor(item)}"; pictured = [item]; }
            var body = new DockPanel();
            foreach (var itemPhoto in pictured)
            {
                var row = new ItemRow(itemPhoto, _photosRoot, preparePhotoPresentation: false);
                var image = new AsyncPhoto { Width = 36, Height = 54, Margin = new(0, 0, 4, 0), Tag = row, ToolTip = row.Title };
                image.SetBinding(AsyncPhoto.PhotoPathProperty, new Binding(nameof(ItemRow.PreviewPath)) { Source = row });
                photos.Children.Add(image); DeferredPhotos.Attach(image, row);
            }
            if (pictured.Count == 0) photos.Children.Add(new AnimatedIcon { Kind = AnimatedIconKind.Wardrobe, Width = 32, Height = 40 });
            DockPanel.SetDock(photos, Dock.Left); body.Children.Add(photos);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            var action = operation.Kind switch
            {
                SyncOperationKind.Delete => "Eliminar", SyncOperationKind.Restore => "Restaurar", SyncOperationKind.UndoWear => "Deshacer uso",
                SyncOperationKind.WearWithLaundry => "Uso y lavado", SyncOperationKind.SetLaundryAvailability => "Disponibilidad", _ => "Guardar cambios"
            };
            text.Children.Add(new TextBlock { Text = $"{kind} · {action} · {group.Count()} cambio(s)", Foreground = (Brush)FindResource("MutedBrush"), FontSize = 12, Margin = new(0, 5, 0, 0), TextWrapping = TextWrapping.Wrap });
            body.Children.Add(text);
            SettingsPendingChanges.Children.Add(new Border { Child = body, Background = (Brush)FindResource("PanelBrush"), CornerRadius = new(14), Padding = new(16), Margin = new(0, 0, 0, 10) });
        }
        if (groups.Length > 30) SettingsPendingChanges.Children.Add(new TextBlock { Text = $"Y {groups.Length - 30} elementos más por enviar.", Foreground = (Brush)FindResource("MutedBrush") });
    }
}
