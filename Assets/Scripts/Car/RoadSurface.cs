using UnityEngine;

// Place on the same GameObject as the ground collider.
[DisallowMultipleComponent]
public sealed class RoadSurface : MonoBehaviour
{
    public enum Kind { Asphalt, Dirt, Sand, Grass }

    public Kind surface;

    public static Kind At(Collider ground) =>
        ground != null && ground.TryGetComponent(out RoadSurface marker)
            ? marker.surface : Kind.Asphalt;

    // Gameplay calibration relative to each tyre's dry road curves.
    public static (float forward, float lateral, float rolling) Profile(Kind kind) => kind switch
    {
        Kind.Dirt  => (.76f, .68f, .040f),
        Kind.Sand  => (.53f, .48f, .095f),
        Kind.Grass => (.63f, .55f, .060f),
        _          => (1f, 1f, .015f)
    };
}
