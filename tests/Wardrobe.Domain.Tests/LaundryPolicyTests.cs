using System.Reflection;
using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class LaundryPolicyTests
{
    private static readonly DateTimeOffset Start = new(2026, 10, 8, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ExistingComposerReevaluatesTheDeadlineBeforeCandidateSearch()
    {
        var anchor = ClothingItem.Create("T1", "Camisa");
        var pants = ClothingItem.Create("P1", "Pantalón");
        pants.Availability = Availability.Laundry;
        pants.Laundry = (LaundryHold)MakeHold(Start, Start.AddHours(96));
        var clock = new LaundryClock { Now = Start.AddHours(95) };
        var composer = new OutfitComposer([anchor, pants], anchor.Id, clock: clock);
        Assert.DoesNotContain(composer.EligibleCandidates(OutfitSlot.Bottoms), i => i.Id == pants.Id);
        clock.Now = Start.AddHours(96);
        Assert.Contains(composer.EligibleCandidates(OutfitSlot.Bottoms), i => i.Id == pants.Id);
        Assert.Equal(anchor.Id, composer.Selected(OutfitSlot.Base)?.Id);
        Assert.Equal(Availability.Laundry, pants.Availability);
        Assert.NotNull(pants.Laundry);
    }

    [Fact]
    public void ComposerUsesExplicitClockWithoutChangingStoredAvailability()
    {
        var source = ClothingItem.Create("T1", "Camisa");
        source.Availability = Availability.Laundry;
        source.Laundry = (LaundryHold)MakeHold(Start, Start.AddHours(96));
        var clock = new LaundryClock { Now = Start.AddHours(96) };
        var constructor = typeof(OutfitComposer).GetConstructor([typeof(IReadOnlyCollection<ClothingItem>), typeof(string), typeof(OutfitOccasion?), typeof(TimeProvider)]);
        Assert.NotNull(constructor);
        var composer = (OutfitComposer)constructor.Invoke([new[] { source }, "T1", null, clock]);
        Assert.Equal("T1", composer.AnchorId);
        Assert.Equal(Availability.Laundry, source.Availability);
        clock.Now = Start.AddHours(96).AddTicks(-1);
        var blocked = (OutfitComposer)constructor.Invoke([new[] { source }, "T1", null, clock]);
        Assert.Null(blocked.AnchorId);
    }

    private sealed class LaundryClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public void TimedLaundryReturnsAt96Hours()
    {
        var hold = MakeHold(Start, Start.AddHours(96));
        Assert.Equal(Availability.Laundry, Effective(Availability.Laundry, hold, Start.AddHours(96).AddTicks(-1)));
        Assert.Equal(Availability.Available, Effective(Availability.Laundry, hold, Start.AddHours(96)));
        Assert.Equal(Availability.Available, Effective(Availability.Laundry, hold, Start.AddDays(10)));
    }

    [Theory]
    [InlineData("Camiseta")]
    [InlineData(" camisa ")]
    [InlineData("POLO")]
    [InlineData("Bañador")]
    [InlineData("Ropa deportiva")]
    public void FrequentUseCategoriesRequireTimedLaundryHold(string category) =>
        Assert.True(AutomaticLaundryPolicy.RequiresTimedLaundryHold(category));

    [Theory]
    [InlineData("Sudadera")]
    [InlineData("Jersey")]
    [InlineData("Pantalón")]
    [InlineData("Zapatillas")]
    [InlineData("Zapatos")]
    [InlineData("Chaqueta")]
    [InlineData("Accesorio")]
    [InlineData("")]
    public void OtherCategoriesDoNotRequireTimedLaundryHold(string category) =>
        Assert.False(AutomaticLaundryPolicy.RequiresTimedLaundryHold(category));

    [Theory]
    [InlineData(Availability.Repair)]
    [InlineData(Availability.Retired)]
    [InlineData(Availability.Available)]
    public void ManualStatesNeverExpire(Availability stored) =>
        Assert.Equal(stored, Effective(stored, MakeHold(Start, Start.AddHours(96)), Start.AddDays(10)));

    [Fact]
    public void ManualLaundryWithoutDeadlineStaysUnavailable() =>
        Assert.Equal(Availability.Laundry, Effective(Availability.Laundry, null, Start.AddDays(10)));

    [Fact]
    public void InvalidDeadlineCannotSilentlyReleaseLaundry() =>
        Assert.Equal(Availability.Laundry, Effective(Availability.Laundry, MakeHold(Start, Start.AddHours(1)), Start.AddDays(10)));

    internal static object MakeHold(DateTimeOffset started, DateTimeOffset available)
    {
        var type = typeof(ClothingItem).Assembly.GetType("Wardrobe.Domain.LaundryHold");
        Assert.NotNull(type);
        var id = Guid.Parse("11111111-1111-1111-1111-111111111111");
        return Activator.CreateInstance(type, id, id, started, available)!;
    }

    private static Availability Effective(Availability stored, object? hold, DateTimeOffset now)
    {
        var type = typeof(ClothingItem).Assembly.GetType("Wardrobe.Domain.LaundryPolicy");
        Assert.NotNull(type);
        var method = type.GetMethod("EffectiveAvailability", BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(method);
        return (Availability)method.Invoke(null, [stored, hold, now])!;
    }
}
