using FluentAssertions;

namespace Engine.Tests.Rendering;

// Each room at each quality held within its measured difference from its reference.
public sealed partial class BounceRoomsTests
{
    // Each view at each quality against its reference traced with every face's gloss, each face
    // after the first sending on its diffuse share of what its gloss leaves, as the split's rays
    // light what they meet by its gloss and its diffuse share of what the gloss leaves
    // (reflectedShare in gi_split.slang). The split cascades light every pixel and each pixel
    // marches to the glow lights itself, so Low and Medium, whose cascades differ in the third
    // alone, read alike. Each bound is the share of its light a view may differ from its reference
    // by, a difference the view reads with 15% over it, from under a fiftieth to under a third, the
    // widest in the strip's room, where the light the strip throws on the wall it is mounted on
    // lies within a fifth of a block of the strip, and in the corridor.
    [NeedsRayQueryTheory]
    [InlineData(1, GlobalIllumination.Low, 0.093, Skip = SplitHolds.ReflectsAlone)]
    [InlineData(1, GlobalIllumination.Medium, 0.093, Skip = SplitHolds.ReflectsAlone)]
    [InlineData(1, GlobalIllumination.High, 0.092, Skip = SplitHolds.ReflectsAlone)]
    [InlineData(2, GlobalIllumination.Low, 0.082, Skip = SplitHolds.OverTheGrid)]
    [InlineData(2, GlobalIllumination.Medium, 0.082, Skip = SplitHolds.OverTheGrid)]
    [InlineData(2, GlobalIllumination.High, 0.064, Skip = SplitHolds.OverTheGrid)]
    [InlineData(3, GlobalIllumination.Low, 0.295, Skip = SplitHolds.ReflectsAlone)]
    [InlineData(3, GlobalIllumination.Medium, 0.295, Skip = SplitHolds.ReflectsAlone)]
    [InlineData(3, GlobalIllumination.High, 0.164, Skip = SplitHolds.OverTheGrid)]
    [InlineData(4, GlobalIllumination.Low, 0.100, Skip = SplitHolds.OverTheGrid)]
    [InlineData(4, GlobalIllumination.Medium, 0.101, Skip = SplitHolds.OverTheGrid)]
    [InlineData(4, GlobalIllumination.High, 0.091, Skip = SplitHolds.OverTheGrid)]
    [InlineData(5, GlobalIllumination.Low, 0.018, Skip = SplitHolds.HorizonWays)]
    [InlineData(5, GlobalIllumination.Medium, 0.018, Skip = SplitHolds.HorizonWays)]
    [InlineData(5, GlobalIllumination.High, 0.018)]
    [InlineData(6, GlobalIllumination.Low, 0.225, Skip = SplitHolds.OverTheGrid)]
    [InlineData(6, GlobalIllumination.Medium, 0.225, Skip = SplitHolds.OverTheGrid)]
    [InlineData(6, GlobalIllumination.High, 0.215, Skip = SplitHolds.OverTheGrid)]
    [InlineData(7, GlobalIllumination.Low, 0.052, Skip = SplitHolds.OverTheGrid)]
    [InlineData(7, GlobalIllumination.Medium, 0.055, Skip = SplitHolds.OverTheGrid)]
    [InlineData(7, GlobalIllumination.High, 0.051, Skip = SplitHolds.OverTheGrid)]
    [InlineData(8, GlobalIllumination.Low, 0.067, Skip = SplitHolds.OverTheGrid)]
    [InlineData(8, GlobalIllumination.Medium, 0.067, Skip = SplitHolds.OverTheGrid)]
    [InlineData(8, GlobalIllumination.High, 0.060, Skip = SplitHolds.OverTheGrid)]
    [InlineData(9, GlobalIllumination.Low, 0.086)]
    [InlineData(9, GlobalIllumination.Medium, 0.086)]
    [InlineData(9, GlobalIllumination.High, 0.086)]
    public void Each_Room_Reads_Within_Its_Measured_Difference_From_Its_Reference(int view, GlobalIllumination quality, double bound)
    {
        var share = Differs(view, quality);
        share.Should().BeLessThan(bound, $"view {view} at {quality} differs from its reference by {share:0.000} of its light");
    }
}
