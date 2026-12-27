namespace Engine.Tests.Rendering;

// The reasons the tests of global illumination are held where the split cascades read over the
// bounds they keep, each naming what lifts the hold.
internal static class SplitHolds
{
    // A reflection reads the environment alone until it reads the split store.
    internal const string ReflectsAlone = "A surface reflects the environment's light alone until its reflection is read from "
        + "the split store along the way it mirrors, so this test reads the environment's light where the store's would "
        + "stand.";

    // A face that lets a share of the light through stops the split's rays whole.
    internal const string LightThrough = "The split's rays stop at a face that lets a share of the light through, so a floor "
        + "under such faces reads none of the sky's light they let through until the split's rays carry that share past it.";

    // A wall thinner than the field's cells lets the split's light through.
    internal const string ThinWalls = "The split's light leaks through a wall thinner than the field's cells, so the light on "
        + "the wall's far side reaches the side this test reads until the split's light stops at such a wall.";

    // The store's own light, which the split's hits take their bounce from, lags a change.
    internal const string BounceLag = "The split's hits take their bounce from the store's own light, which follows a change over "
        + "many frames, so the indirect light this test reads lingers after the change until the store follows a change within "
        + "frames.";

    // The store follows a change at a pace set by where a probe's cell lies within its repeat.
    internal const string StoresPace = "The split store's light follows a change at a pace that depends on where a probe's cell "
        + "lies within the store's repeat, so a scene placed off a whole repeat reads apart from the same scene at the origin in "
        + "the frames this test reads until the store follows a change at one pace across its repeat.";

    // The split store's light far from the world's origin differs from its light at the origin.
    internal const string FarStore = "Past a million units from the world's origin the split store's light differs from the "
        + "same light at the origin by more than this test allows, so a room placed there reads apart from the room at the "
        + "origin until the store's light reads far from the origin as at it.";

    // An open fault of the module, its horizon ways. The finest probes' light merged along a way
    // about a point's face reads under the light there.
    internal const string HorizonWays = "An open fault of the module, the horizon ways. A point takes the finest probes' light "
        + "merged along cascade 1's ways, and along a way whose middle lies within 12 degrees of the plane of the point's face "
        + "that light reads under the light the way meets above the plane, so a face takes less light than its reference until "
        + "the module's merged light along such a way reads the light above the plane.";

    // An open fault of the module, its grazing face. A ray that leaves its face grazing it meets
    // the face's plane again in a coarser cascade.
    internal const string GrazingFace = "An open fault of the module, the grazing face. A ray of the split's that leaves its face "
        + "grazing it and passes the band its first cascade reads that face within meets the face's plane again within the wider "
        + "band of a coarser cascade, so a floor takes less of the sky than its plane leaves open until the module's leaving "
        + "march reads no hit of the face it leaves in a coarser cascade.";

    // A fault of the module, its leaving band. A ray that leaves a point lying deep within a sheet
    // reads every depth down to its start's as the face it leaves.
    internal const string LeavingBand = "A fault of the module, the leaving band. A ray of the split's that leaves a seen point "
        + "lying deep within a sheet reads every depth of the field down to its start's as the face it leaves, so a ray that "
        + "meets a second sheet within that depth passes it, and the inside of a closed room of sheets takes the sky's light "
        + "through them until the module's leaving march reads the face it leaves to no deeper than a band under the field's "
        + "surface.";

    // A pool of the split store that is full refuses the probes past what it holds.
    internal const string FullPools = "Where the split's rays march the scene's field in a small window, the store's pools for "
        + "its wider cascades are full and refuse some probes in each frame, so in some starts a patch of the floor takes its "
        + "light from the probes around it and the floor's light steps at the patch's edge until the pools hold every probe "
        + "the view asks for.";

    // The split reads over a bound the grid's probes met, for a cause not yet read.
    internal const string OverTheGrid = "The split cascades read over the bound the grid's probes met in this test, for a cause "
        + "not yet read, so the test is held until the split meets that bound.";
}
