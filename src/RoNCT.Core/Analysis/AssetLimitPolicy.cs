namespace RoNCT.Core.Analysis;

/// <summary>
/// Single source of truth for the per-mod asset-analysis limit:
/// a positive value caps the number of parsed assets per pak; zero or a
/// negative value means unlimited.
/// </summary>
public static class AssetLimitPolicy
{
    public const int Default = 100;

    public static int Resolve(int configured) =>
        configured > 0 ? configured : int.MaxValue;
}
