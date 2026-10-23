using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Wardrobe.App;
using Wardrobe.Domain;
using Wardrobe.Persistence;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

internal static partial class Program
{
    private static void RunComposerLayoutChecks(string output)
    {
        var root = Directory.CreateTempSubdirectory("wardrobe-composer-layout-").FullName;
        var photos = Directory.CreateDirectory(Path.Combine(root, "photos")).FullName;
        var store = new WardrobeStore(Path.Combine(root, "wardrobe.db")); store.Initialize();
        foreach (var item in new[] { TodayItem("TOP", "Camisa", ColorFamily.Navy), TodayItem("BOTTOM", "Chino", ColorFamily.Beige), TodayItem("SHOES", "Zapatos", ColorFamily.White) }) store.Save(item);
        using (var image = new Image<Rgba32>(8, 10, Color.Gray.ToPixel<Rgba32>())) image.SaveAsPng(Path.Combine(photos, "top.png"));
        var photographed = store.GetById("TOP")!; photographed.AddPhoto(new("top.png", PhotoRole.Front, "top.png", "top.png")); store.Save(photographed);
        var pending = store.GetPendingSyncOperations().Count;
        var app = CreateSmokeApplication();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var dashboard = new WardrobeDashboard(store, photos, store.GetById("TOP"), 0);
        var window = new Window { Content = dashboard, Width = 1360, Height = 900, Left = -10000, Top = -10000 };
        try
        {
            window.Show(); Pump();
            var name = (TextBox)dashboard.FindName("BuilderNameBox"); name.Text = "Borrador que conservo";
            var opener = PickerButton(dashboard, OutfitSlot.Bottoms);
            var picker = OpenPicker(dashboard, OutfitSlot.Bottoms);
            var surface = (FrameworkElement)dashboard.FindName("PickerOverlay");
            Require(surface.TranslatePoint(new(0, 0), dashboard).X >= 400 && surface.ActualWidth >= 360 &&
                surface.ActualWidth <= dashboard.ActualWidth * .55,
                "WideComposerKeepsThePickerBesideTheCompositionInsteadOfCoveringIt");
            var composition = (FrameworkElement)dashboard.FindName("PickerCompositionPanel");
            Require(composition.IsVisible && composition.TranslatePoint(new(composition.ActualWidth, 0), dashboard).X <=
                surface.TranslatePoint(new(0, 0), dashboard).X,
                "WideComposerShowsTheSelectedOutfitWithoutOverlap");
            Require(Descendants<Button>(composition).Where(button => button.Tag is ItemRow).All(button => button.Height <= 150),
                "ComposerContextKeepsChosenPhotosCompact");
            var contextCards = ((System.Windows.Controls.Primitives.UniformGrid)((ContentControl)dashboard.FindName("PickerCompositionHost")).Content).Children.OfType<Border>().ToArray();
            Require(contextCards.Length > 0 && contextCards.All(card => card.ActualHeight <= 300),
                "ComposerContextCardsDoNotStretchToFillAnOtherwiseEmptyPane");
            Require(Descendants<TextBlock>(composition).Any(t => t.Text == name.Text) &&
                Descendants<Button>(composition).Any(b => b.Tag is ItemRow row && row.Item.Id == "TOP"),
                "PickerContextReflectsTheActualDraftNameAndChosenGarments");
            var resultsViewport = Descendants<ScrollViewer>(picker).Single(s => Descendants<Panel>(s).Any(p => p.Name == "PickerStrategyGroups"));
            Require(resultsViewport.ActualHeight >= 200, "WidePickerReservesUsefulSpaceForGarmentPhotos");
            var keyboardCancel = (Button)picker.FindName("CancelButton");
            var compositionPhoto = Descendants<Button>(composition).Single(b => b.Tag is ItemRow);
            keyboardCancel.Focus();
            for (var step = 0; step < 24 && !compositionPhoto.IsKeyboardFocused; step++)
            { ((UIElement)Keyboard.FocusedElement).MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)); Pump(); }
            Require(compositionPhoto.IsKeyboardFocused, "SplitPickerKeyboardCycleIncludesTheCompositionPhotos");
            window.Width = 820; Pump();
            Require(picker.IsKeyboardFocusWithin, "CollapsingTheFocusedCompositionReturnsFocusToThePicker");
            window.Width = 1360; Pump();
            Directory.CreateDirectory(output); Render(window, Path.Combine(output, "composer-wide.png"));
            ((TextBox)picker.FindName("SearchBox")).Text = "filtro conservado";
            ((RadioButton)picker.FindName("ManualCatalogButton")).IsChecked = true;
            window.Width = 820; window.Height = 740; Pump();
            Require(surface.TranslatePoint(new(0, 0), dashboard).X < 50 && surface.ActualWidth >= dashboard.ActualWidth * .8 && !composition.IsVisible,
                "NarrowComposerUsesAnInternalOverlayWithoutASqueezedSplitView");
            Require(ReferenceEquals(picker, ((ContentControl)dashboard.FindName("PickerHost")).Content) && name.Text == "Borrador que conservo" && PickerSelection(dashboard, OutfitSlot.Base) == "TOP",
                "ResizingTheComposerPreservesThePickerAndUnsavedDraft");
            Require(((TextBox)picker.FindName("SearchBox")).Text == "filtro conservado" && ((RadioButton)picker.FindName("ManualCatalogButton")).IsChecked == true,
                "ResizingKeepsTheCurrentSearchAndCatalogMode");
            ((TextBox)picker.FindName("SearchBox")).Clear();
            ((RadioButton)picker.FindName("RecommendationsButton")).IsChecked = true; Pump();
            Require(resultsViewport.ActualHeight >= 170, "NarrowPickerKeepsItsPhotoListUsable");
            Render(window, Path.Combine(output, "composer-narrow.png"));
            window.Width = 620; window.Height = 580;
            ((Expander)picker.FindName("PickerFilters")).IsExpanded = true;
            ((Expander)picker.FindName("HarmonyGuide")).IsExpanded = true;
            Pump();
            var cancel = (Button)picker.FindName("CancelButton");
            Require(resultsViewport.ActualHeight >= 120 && cancel.TranslatePoint(new(0, cancel.ActualHeight), picker).Y <= picker.ActualHeight + 1 &&
                ((ScrollViewer)picker.FindName("PickerFiltersScroll")).ScrollableHeight > 0,
                "SmallPickerScrollsExpandedHelpWithoutHidingCandidatesOrCancel");
            cancel.Focus(); cancel.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)); Pump();
            Require(picker.IsKeyboardFocusWithin, "SmallPickerKeepsKeyboardNavigationInsideTheSelector");
            window.Width = 1360; window.Height = 900; Pump();
            Require(composition.IsVisible, "CancellationIsExercisedInTheActualSplitLayout");
            ((Button)picker.FindName("CancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Require(((ContentControl)dashboard.FindName("PickerHost")).Content is null && ((Grid)dashboard.FindName("DashboardContent")).IsEnabled &&
                name.Text == "Borrador que conservo" && opener.IsKeyboardFocusWithin,
                "CancellingTheSplitPickerReturnsFocusAndKeepsTheDraft");
            window.Height = 900; Pump();
            var chosenPicker = OpenPicker(dashboard, OutfitSlot.Bottoms);
            ((RadioButton)chosenPicker.FindName("ManualCatalogButton")).IsChecked = true; Pump();
            Descendants<Button>(chosenPicker).Single(b => Equals(b.Content, "Elegir") && Equals(b.Tag, "BOTTOM")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Require(PickerSelection(dashboard, OutfitSlot.Bottoms) == "BOTTOM" && PickerSelection(dashboard, OutfitSlot.Base) == "TOP" &&
                name.Text == "Borrador que conservo" && ((ContentControl)dashboard.FindName("PickerHost")).Content is null &&
                ((FrameworkElement)dashboard.FindName("DashboardContent")).IsVisible,
                "ChoosingFromTheSplitPickerChangesOnlyTheTargetSlotAndRestoresTheEditor");
            dashboard.BeginCreateOutfit(); Pump();
            ((Button)dashboard.FindName("DiscardOutfitButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            var baseOpener = (Button)dashboard.FindName("CreateFromGarmentButton");
            baseOpener.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Require(composition.IsVisible && !Descendants<Button>(composition).Any(b => b.Tag is ItemRow),
                "ChoosingAnInitialGarmentShowsAnEmptyContextNotTheDiscardedOutfit");
            var initialPicker = (UserControl)((ContentControl)dashboard.FindName("PickerHost")).Content;
            ((Button)initialPicker.FindName("CancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Require(baseOpener.IsKeyboardFocusWithin && ((FrameworkElement)dashboard.FindName("CreateChoicePanel")).IsVisible,
                "CancellingTheInitialGarmentPickerReturnsToTheCreateChoice");
            Require(store.GetPendingSyncOperations().Count == pending && store.GetOutfits().Count == 0,
                "ComposerLayoutAndPickerCancellationDoNotSaveOrQueueChanges");
        }
        finally { window.Close(); app.Shutdown(); }
        Console.WriteLine("PASS: Responsive native composer layout and draft preservation.");
    }
}
