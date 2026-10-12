using System.Text.Json;
using Wardrobe.Domain;
using Wardrobe.Today.Models;

namespace Wardrobe.Today;
public sealed class TodayOutfitService
{
    public IReadOnlyList<TodayOutfitProposal> Generate(TodayCatalogInput catalog,TodayClimateContext climate,DateOnly day,OutfitOccasion occasion,DateTimeOffset? now=null)
    {
        var lastWorn = catalog.History.Where(w => w.Date <= day).GroupBy(w => w.ItemId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (DateOnly?)g.Max(w => w.Date), StringComparer.Ordinal);
        DateOnly? Recency(string id) => lastWorn.GetValueOrDefault(id);
        var wardrobe=LaundryPolicy.Project(catalog.Garments,now ?? TimeProvider.System.GetUtcNow()).Where(i=>i.Availability==Availability.Available &&
            OutfitSlots.Resolve(i.Category) is not (OutfitSlot.Swimwear or OutfitSlot.Unknown) && i.StyleProfile!=GarmentStyleProfile.Unknown).ToArray();
        var byId=wardrobe.ToDictionary(i=>i.Id,StringComparer.Ordinal);
        var proposals=new List<TodayOutfitProposal>();
        void Add(ClothingItem anchor,IReadOnlyList<ClothingItem> pieces,string? source)
        {
            if (!new CompleteOutfit(pieces,OutfitSlots.Missing(OutfitEligibility.ActiveSlotsFor(anchor),pieces)).IsComplete ||
                pieces.GroupBy(i=>OutfitSlots.Resolve(i.Category)).Any(g=>g.Count()>1) || !OutfitStyleRules.Assess(occasion,anchor,pieces).IsCompatible) return;
            var ids=pieces.Select(i=>i.Id).Order(StringComparer.Ordinal).ToArray(); var signature=JsonSerializer.Serialize(ids);
            if (proposals.Any(p=>p.Key==signature)) return;
            // The optional outer layer can vary without making this a genuinely new daily look.
            // Prefer fewer ideas over showing the same base/top, bottoms and footwear repeatedly.
            var adjusted=Adjusted(pieces,climate);
            var reason=climate.Band==ThermalBand.None?"Una idea con tu ropa":!adjusted?"Sin ajuste meteorológico · revisa las capas y mangas":climate.Band switch
            {ThermalBand.Cold=>"Con una capa para el frío",ThermalBand.Cool=>"Con una capa para el fresco",ThermalBand.Hot=>"Sin capas para el calor",_=>climate.CoolLater?"Suave ahora; puede refrescar después":"Para un día templado"};
            if (climate.IsSaved && climate.Band!=ThermalBand.None) reason+=" · tiempo guardado";
            proposals.Add(new(signature,anchor.Id,ids,occasion,reason,adjusted,source)
                { LastWorn = ids.Select(Recency).Max() });
        }
        // Saved ideas are assessed in full, not silently repaired or constrained by the base sample.
        foreach(var saved in catalog.SavedOutfits.OrderBy(o=>o.Id,StringComparer.Ordinal))
        {
            if (saved.ItemIds.Count==0 || saved.ItemIds.Any(id=>!byId.ContainsKey(id))) continue;
            var pieces=saved.ItemIds.Select(id=>byId[id]).DistinctBy(i=>i.Id).ToArray();
            var anchor=pieces.Where(i=>OutfitSlots.Resolve(i.Category) is OutfitSlot.Base or OutfitSlot.MidLayer)
                .OrderBy(i=>OutfitSlots.Resolve(i.Category)).ThenBy(i=>i.Id,StringComparer.Ordinal).FirstOrDefault();
            if(anchor is not null) Add(anchor,pieces,saved.Id);
        }
        var pool=wardrobe.Where(i=>climate.Band!=ThermalBand.Hot || climate.CoolLater || OutfitSlots.Resolve(i.Category) is not (OutfitSlot.MidLayer or OutfitSlot.Outerwear)).ToArray();
        if(climate.Band is ThermalBand.Cold or ThermalBand.Cool) pool=pool.Where(i=>OutfitSlots.Resolve(i.Category)!=OutfitSlot.Bottoms || !i.Category.StartsWith("Short",StringComparison.OrdinalIgnoreCase)).ToArray();
        var bases=pool.Where(i=>OutfitSlots.Resolve(i.Category) is OutfitSlot.Base or OutfitSlot.MidLayer && OutfitStyleRules.Assess(occasion,i,[i]).IsCompatible)
            .GroupBy(i=>Priority(i,climate)).OrderBy(g=>g.Key).SelectMany(group=>
            {
                var ordered=group.OrderBy(i=>i.Id,StringComparer.Ordinal).ToArray(); var offset=day.DayNumber%ordered.Length;
                return ordered.Skip(offset).Concat(ordered.Take(offset));
            }).OrderBy(i => Priority(i, climate)).ThenBy(i => Recency(i.Id)).Take(12);
        // Search reduces equivalent rule inputs by ID. Choose their least-recent
        // representative before that reduction, retaining climate and style inputs.
        var companionPool = pool.GroupBy(i => (Slot: OutfitSlots.Resolve(i.Category), i.StyleProfile,
                Color: GarmentColor.For(i), Tshirt: i.Category.Equals("Camiseta", StringComparison.OrdinalIgnoreCase)))
            .Select(g => g.OrderBy(i => Priority(i, climate)).ThenBy(i => Recency(i.Id)).ThenBy(i => i.Id, StringComparer.Ordinal).First()).ToArray();
        foreach(var anchor in bases)
        {
            var needsLayer=climate.Band is ThermalBand.Cold or ThermalBand.Cool || climate.CoolLater;
            var result=needsLayer
                ? OutfitProposalSearch.FindWithLayers(anchor,companionPool,occasion,PaletteIntent.Balanced,includeOptionalOuterwear:true)
                : OutfitProposalSearch.Find(anchor,companionPool,occasion,PaletteIntent.Balanced);
            if(result.Outfit.IsComplete) Add(anchor,result.Outfit.Items,null);
        }
        var byKey = proposals.ToDictionary(p => p.Key, StringComparer.Ordinal);
        var ranked = proposals.GroupBy(p => p.WeatherAdjusted).OrderByDescending(g => g.Key)
            .SelectMany(g => WardrobeUsageInsights.RankToday(g.Select(p => new UsageCandidate(p.Key, p.ItemIds)), catalog.History, day))
            .Select(c => byKey[c.Key]).OrderByDescending(p => p.WeatherAdjusted).ThenBy(p => p.LastWorn)
            .ThenBy(p => p.SourceOutfitId is null ? 1 : 0).ThenBy(p => p.SourceOutfitId, StringComparer.Ordinal)
            .ThenBy(p => p.Key, StringComparer.Ordinal);
        var cores = new HashSet<string>(StringComparer.Ordinal);
        return ranked.Where(p => cores.Add(CoreSignature(p.ItemIds.Select(id => byId[id])))).Take(3).ToArray();
    }
    private static int Priority(ClothingItem item,TodayClimateContext climate)
    {
        if(climate.Band is ThermalBand.Cold or ThermalBand.Cool) return OutfitSlots.Resolve(item.Category)==OutfitSlot.MidLayer ? 0 :
            item.SleeveLength==SleeveLength.Long || (item.Season??"").Contains("invierno",StringComparison.OrdinalIgnoreCase) ? 1:2;
        if(climate.Band==ThermalBand.Hot) return item.SleeveLength is SleeveLength.Short or SleeveLength.Sleeveless ||
            (item.Season??"").Contains("verano",StringComparison.OrdinalIgnoreCase) ? 0:1;
        return 0;
    }
    private static string CoreSignature(IEnumerable<ClothingItem> items) => string.Join("|", items
        .Where(item => OutfitSlots.Resolve(item.Category) is OutfitSlot.Base or OutfitSlot.MidLayer or OutfitSlot.Bottoms or OutfitSlot.Footwear)
        .OrderBy(item => OutfitSlots.Resolve(item.Category)).ThenBy(item => item.Id, StringComparer.Ordinal)
        .Select(item => $"{OutfitSlots.Resolve(item.Category)}:{item.Id}"));
    private static bool Adjusted(IReadOnlyList<ClothingItem> items,TodayClimateContext climate)
    {
        if(climate.Band==ThermalBand.None) return false;
        var layered=items.Any(i=>OutfitSlots.Resolve(i.Category) is OutfitSlot.MidLayer or OutfitSlot.Outerwear);
        if(climate.Band is ThermalBand.Cold or ThermalBand.Cool) return layered && items.Any(i=>OutfitSlots.Resolve(i.Category)==OutfitSlot.Bottoms && !i.Category.StartsWith("Short",StringComparison.OrdinalIgnoreCase));
        if(climate.Band==ThermalBand.Hot) return !layered && items.Any(i=>OutfitSlots.Resolve(i.Category)==OutfitSlot.Base &&
            (i.SleeveLength is SleeveLength.Short or SleeveLength.Sleeveless || (i.Season??"").Contains("verano",StringComparison.OrdinalIgnoreCase)));
        return !items.Any(i=>OutfitSlots.Resolve(i.Category)==OutfitSlot.Outerwear && (i.Season??"").Contains("invierno",StringComparison.OrdinalIgnoreCase));
    }
}
