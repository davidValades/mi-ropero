using Wardrobe.Domain;
namespace Wardrobe.App;
public partial class WardrobeDashboard
{
    public void OpenTodayProposal(TodayOutfitProposal proposal)
    {
        void Open() => BuilderAction(() =>
        {
            var wardrobe = _store.GetAll();
            var byId = wardrobe.ToDictionary(i => i.Id, StringComparer.Ordinal);
            if (!proposal.ItemIds.Contains(proposal.BaseId) || proposal.ItemIds.Any(id => !byId.TryGetValue(id, out var item) || item.Availability != Availability.Available))
                throw new InvalidOperationException("Alguna prenda ya no está disponible. Actualiza Hoy.");
            var draft = new OutfitComposer(wardrobe, proposal.BaseId, proposal.Occasion, _clock, ReadDesktopRecommendationContext(wardrobe));
            foreach (var slot in draft.ActiveSlots.Where(s => !draft.IsLocked(s))) draft.Choose(slot, null);
            foreach (var id in proposal.ItemIds)
            {
                var slot = OutfitSlots.Resolve(byId[id].Category);
                if (!draft.IsLocked(slot)) draft.Choose(slot, id);
            }
            if (!draft.Build().Items.Select(i => i.Id).Order(StringComparer.Ordinal).SequenceEqual(proposal.ItemIds.Order(StringComparer.Ordinal)))
                throw new InvalidOperationException("Este conjunto ya no corresponde a las prendas disponibles.");
            _composer = draft; _anchor = byId[proposal.BaseId]; BuilderNameBox.Text = "Idea de hoy";
            BuilderHint.Text = proposal.Reason; RenderBuilder(); ShowEditor(); BuilderScroll.ScrollToTop();
        });
        if (!TryConfirmDiscardDraft(Open)) Open();
    }
}
