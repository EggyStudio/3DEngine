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

    // A ray of the split's that leaves the field brings the sky's light and none of its share.
    internal const string SkyLeftUnshared = "A ray of the split's that leaves the field brings the sky's light but none of the share of "
        + "the sky the store lets through along its way, so a floor under the open sky reflects none of the sky until such a ray "
        + "counts in that share.";

    // The split reads over a bound the grid's probes met, for a cause not yet read.
    internal const string OverTheGrid = "The split cascades read over the bound the grid's probes met in this test, for a cause "
        + "not yet read, so the test is held until the split meets that bound.";
}
