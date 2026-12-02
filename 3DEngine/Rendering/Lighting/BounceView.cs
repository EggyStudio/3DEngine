namespace Engine;

/// <summary>What <c>BounceViewRenderer</c> draws of global illumination, as <c>gi.show</c> names it.</summary>
internal enum BounceView
{
    /// <summary>Nothing, the window as it is.</summary>
    None,

    /// <summary>The window's light against a reference, red where the frame is brighter and blue where it is darker.</summary>
    Difference,
}
