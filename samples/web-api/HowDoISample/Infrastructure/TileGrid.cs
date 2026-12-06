namespace ThinkGeo.UI.WebApi.HowDoI
{
    /// <summary>The z/x/y grid every sample's tile routes take.</summary>
    // From ThinkGeo 15.2 this class is not needed: the SDK's tile methods answer null for a tile off the grid.
    public static class TileGrid
    {
        /// <summary>A tile on the grid: a zoom from 0 to the most the sample serves, and a column and row inside it.</summary>
        public static bool Contains(int z, long x, long y, int maxZoom = 22) =>
            z >= 0 && z <= maxZoom && x >= 0 && y >= 0 && x < 1L << z && y < 1L << z;
    }
}
